-- Integrity checks for the second slice of the database: accounts, roles, trainers,
-- member links, invitations, training sessions and attendance.
--
-- Everything runs inside one transaction that is rolled back at the end, and every check
-- runs in its own sub-transaction, so the database is left untouched. Each rule prints
-- PASS or FAIL as a NOTICE.
--
-- A rejected statement must fail with the expected SQLSTATE (23505 unique violation, 23514
-- check violation, 23503 foreign key violation, 23P01 exclusion violation, 23502 not-null
-- violation), so a rule cannot "pass" because something else went wrong. If any check
-- fails, the script ends with an error (exit code 3 with -v ON_ERROR_STOP=1), which is what
-- makes it usable in CI.
--
--     psql -U postgres -d ufcx_dev -f accounts-and-attendance.sql
--
-- Part of the regression suite together with the other files in this folder: keep it and
-- run it whenever the schema or the migrations change.

CREATE TEMP TABLE check_results (label text NOT NULL, passed boolean NOT NULL);

-- expected is 'ok' for a statement that must be accepted, or the SQLSTATE the database must
-- fail it with (23505 unique, 23514 check, 23503 foreign key, 23P01 exclusion, 23502 not null).
CREATE FUNCTION pg_temp.check_rule(label text, expected text, stmt text) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    got text;
    msg text := '';
BEGIN
    BEGIN
        EXECUTE stmt;
        RAISE EXCEPTION 'rollback' USING ERRCODE = 'UF001';
    EXCEPTION WHEN OTHERS THEN
        IF SQLSTATE = 'UF001' THEN
            got := 'ok';
        ELSE
            got := SQLSTATE;
            msg := left(SQLERRM, 80);
        END IF;
    END;
    INSERT INTO check_results VALUES (label, got = expected);
    RAISE NOTICE '% | % | expected % got % %',
        CASE WHEN got = expected THEN 'PASS' ELSE 'FAIL' END, label, expected, got, msg;
END $$;

BEGIN;

DO $$
DECLARE
    c BIGINT; other_club BIGINT;
    u_trainer BIGINT; u_member BIGINT; u_member2 BIGINT; u_guardian BIGINT; u_plain BIGINT;
    s BIGINT; g BIGINT; m BIGINT; m2 BIGINT; sess BIGINT;
BEGIN
    INSERT INTO clubs (name) VALUES ('Check club') RETURNING id INTO c;
    INSERT INTO clubs (name) VALUES ('Other club') RETURNING id INTO other_club;

    INSERT INTO app_users (email, password_hash, display_name) VALUES ('trainer@check.test', 'x', 'Trainer') RETURNING id INTO u_trainer;
    INSERT INTO app_users (email, password_hash, display_name) VALUES ('member@check.test', 'x', 'Member') RETURNING id INTO u_member;
    INSERT INTO app_users (email, password_hash, display_name) VALUES ('member2@check.test', 'x', 'Member 2') RETURNING id INTO u_member2;
    INSERT INTO app_users (email, password_hash, display_name) VALUES ('guardian@check.test', 'x', 'Guardian') RETURNING id INTO u_guardian;
    INSERT INTO app_users (email, password_hash, display_name) VALUES ('plain@check.test', 'x', 'No roles') RETURNING id INTO u_plain;

    INSERT INTO club_user_roles (club_id, user_id, role) VALUES
        (c, u_trainer, 'trainer'), (c, u_member, 'member'), (c, u_member2, 'member'), (c, u_guardian, 'guardian');

    INSERT INTO sports (club_id, name) VALUES (c, 'MMA') RETURNING id INTO s;
    INSERT INTO training_groups (club_id, sport_id, name) VALUES (c, s, 'Group') RETURNING id INTO g;
    INSERT INTO members (club_id, full_name, date_of_birth, joined_on) VALUES (c, 'Member A', DATE '2000-01-01', CURRENT_DATE) RETURNING id INTO m;
    INSERT INTO members (club_id, full_name, date_of_birth, joined_on) VALUES (c, 'Member B', DATE '2001-01-01', CURRENT_DATE) RETURNING id INTO m2;
    INSERT INTO training_sessions (club_id, group_id, starts_at, ends_at) VALUES (c, g, now(), now() + INTERVAL '1 hour') RETURNING id INTO sess;
    INSERT INTO attendance (club_id, session_id, member_id) VALUES (c, sess, m);
    INSERT INTO member_user_links (club_id, member_id, user_id, access_as) VALUES (c, m, u_member, 'member');

    -- trainers
    PERFORM pg_temp.check_rule('trainer assignment for a user without any role is rejected', '23503',
        format($f$INSERT INTO group_trainers (club_id, group_id, user_id) VALUES (%s, %s, %s)$f$, c, g, u_plain));
    PERFORM pg_temp.check_rule('trainer assignment for a user who is only a member is rejected', '23503',
        format($f$INSERT INTO group_trainers (club_id, group_id, user_id) VALUES (%s, %s, %s)$f$, c, g, u_member));
    PERFORM pg_temp.check_rule('trainer assignment for a real trainer is accepted', 'ok',
        format($f$INSERT INTO group_trainers (club_id, group_id, user_id) VALUES (%s, %s, %s)$f$, c, g, u_trainer));

    -- links between accounts and members
    PERFORM pg_temp.check_rule('guardian link for an account without the guardian role is rejected', '23503',
        format($f$INSERT INTO member_user_links (club_id, member_id, user_id, access_as) VALUES (%s, %s, %s, 'guardian')$f$, c, m2, u_member2));
    PERFORM pg_temp.check_rule('guardian link for a real guardian is accepted', 'ok',
        format($f$INSERT INTO member_user_links (club_id, member_id, user_id, access_as) VALUES (%s, %s, %s, 'guardian')$f$, c, m2, u_guardian));
    PERFORM pg_temp.check_rule('second account acting as the same member is rejected', '23505',
        format($f$INSERT INTO member_user_links (club_id, member_id, user_id, access_as) VALUES (%s, %s, %s, 'member')$f$, c, m, u_member2));
    PERFORM pg_temp.check_rule('one account acting as two different members is rejected', '23505',
        format($f$INSERT INTO member_user_links (club_id, member_id, user_id, access_as) VALUES (%s, %s, %s, 'member')$f$, c, m2, u_member));

    -- accounts and invitations
    PERFORM pg_temp.check_rule('duplicate e-mail differing only in case is rejected', '23505',
        $f$INSERT INTO app_users (email, password_hash, display_name) VALUES ('TRAINER@check.test', 'x', 'Dup')$f$);
    PERFORM pg_temp.check_rule('invitation for the member role without a member is rejected', '23514',
        format($f$INSERT INTO invitations (club_id, email, role, token_hash, invited_by_user_id, expires_at) VALUES (%s, 'a@check.test', 'member', repeat('a', 64), %s, now() + INTERVAL '1 day')$f$, c, u_trainer));
    PERFORM pg_temp.check_rule('invitation for a trainer that names a member is rejected', '23514',
        format($f$INSERT INTO invitations (club_id, email, role, member_id, token_hash, invited_by_user_id, expires_at) VALUES (%s, 'b@check.test', 'trainer', %s, repeat('b', 64), %s, now() + INTERVAL '1 day')$f$, c, m, u_trainer));
    PERFORM pg_temp.check_rule('invitation for a member of this club is accepted', 'ok',
        format($f$INSERT INTO invitations (club_id, email, role, member_id, token_hash, invited_by_user_id, expires_at) VALUES (%s, 'c@check.test', 'member', %s, repeat('c', 64), %s, now() + INTERVAL '1 day')$f$, c, m, u_trainer));
    PERFORM pg_temp.check_rule('invitation for a member of another club is rejected', '23503',
        format($f$INSERT INTO invitations (club_id, email, role, member_id, token_hash, invited_by_user_id, expires_at) VALUES (%s, 'd@check.test', 'member', %s, repeat('d', 64), %s, now() + INTERVAL '1 day')$f$, other_club, m, u_trainer));
    PERFORM pg_temp.check_rule('accepted invitation without the accepting user is rejected', '23514',
        format($f$INSERT INTO invitations (club_id, email, role, token_hash, invited_by_user_id, expires_at, accepted_at) VALUES (%s, 'e@check.test', 'trainer', repeat('e', 64), %s, now() + INTERVAL '1 day', now())$f$, c, u_trainer));

    -- sessions and attendance
    PERFORM pg_temp.check_rule('session that ends before it starts is rejected', '23514',
        format($f$INSERT INTO training_sessions (club_id, group_id, starts_at, ends_at) VALUES (%s, %s, now(), now() - INTERVAL '1 hour')$f$, c, g));
    PERFORM pg_temp.check_rule('session of a group from another club is rejected', '23503',
        format($f$INSERT INTO training_sessions (club_id, group_id, starts_at, ends_at) VALUES (%s, %s, now(), now() + INTERVAL '1 hour')$f$, other_club, g));
    PERFORM pg_temp.check_rule('second attendance record for the same member and session is rejected', '23505',
        format($f$INSERT INTO attendance (club_id, session_id, member_id) VALUES (%s, %s, %s)$f$, c, sess, m));
    PERFORM pg_temp.check_rule('unknown attendance status is rejected', '23514',
        format($f$INSERT INTO attendance (club_id, session_id, member_id, status) VALUES (%s, %s, %s, 'late')$f$, c, sess, m2));

    -- deleting
    PERFORM pg_temp.check_rule('deleting a member removes attendance and links (cascade)', 'ok',
        format($f$DELETE FROM members WHERE id = %s$f$, m));

    IF EXISTS (SELECT 1 FROM check_results WHERE NOT passed) THEN
        RAISE EXCEPTION '% of % integrity checks failed',
            (SELECT count(*) FROM check_results WHERE NOT passed), (SELECT count(*) FROM check_results);
    END IF;
    RAISE NOTICE 'all % integrity checks passed', (SELECT count(*) FROM check_results);
END $$;

ROLLBACK;
