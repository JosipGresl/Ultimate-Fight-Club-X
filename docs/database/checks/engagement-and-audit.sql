-- Integrity checks for the fifth slice of the database: competitions, competition entries,
-- notifications, notification deliveries, push devices and the audit log.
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
--     psql -U postgres -d ufcx_dev -f engagement-and-audit.sql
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
    u_admin BIGINT; u_guardian BIGINT; u_trainer BIGINT; u_device BIGINT;
    s BIGINT; s_other BIGINT;
    m1 BIGINT; m2 BIGINT;
    cmp BIGINT; cmp_other BIGINT;
    n1 BIGINT;
BEGIN
    INSERT INTO clubs (name) VALUES ('Check club') RETURNING id INTO c;
    INSERT INTO clubs (name) VALUES ('Other club') RETURNING id INTO other_club;
    INSERT INTO app_users (email, password_hash, display_name) VALUES ('admin@engage.test', 'x', 'Admin') RETURNING id INTO u_admin;
    INSERT INTO app_users (email, password_hash, display_name) VALUES ('guardian@engage.test', 'x', 'Guardian') RETURNING id INTO u_guardian;
    INSERT INTO app_users (email, password_hash, display_name) VALUES ('trainer@engage.test', 'x', 'Trainer') RETURNING id INTO u_trainer;
    INSERT INTO app_users (email, password_hash, display_name) VALUES ('device@engage.test', 'x', 'Only a device') RETURNING id INTO u_device;

    INSERT INTO sports (club_id, name) VALUES (c, 'MMA') RETURNING id INTO s;
    INSERT INTO sports (club_id, name) VALUES (other_club, 'Judo') RETURNING id INTO s_other;
    INSERT INTO members (club_id, full_name, date_of_birth, joined_on) VALUES (c, 'Member 1', DATE '2000-01-01', CURRENT_DATE) RETURNING id INTO m1;
    INSERT INTO members (club_id, full_name, date_of_birth, joined_on) VALUES (c, 'Member 2', DATE '2001-01-01', CURRENT_DATE) RETURNING id INTO m2;

    INSERT INTO competitions (club_id, sport_id, name, starts_on, is_published, created_by_user_id)
        VALUES (c, s, 'Check Open', CURRENT_DATE + 30, TRUE, u_admin) RETURNING id INTO cmp;
    INSERT INTO competitions (club_id, name, starts_on, created_by_user_id)
        VALUES (other_club, 'Other Open', CURRENT_DATE + 30, u_admin) RETURNING id INTO cmp_other;
    INSERT INTO competition_entries (club_id, competition_id, member_id) VALUES (c, cmp, m1);

    INSERT INTO notifications (club_id, recipient_user_id, member_id, type, title, body, dedupe_key)
        VALUES (c, u_guardian, m1, 'medical_expiring', 't', 'b', 'medical_expiring:exam-1:7') RETURNING id INTO n1;
    INSERT INTO notification_deliveries (notification_id, channel, status, attempts, sent_at) VALUES (n1, 'push', 'sent', 1, now());
    INSERT INTO push_devices (user_id, platform, token) VALUES (u_guardian, 'android', 'tok-1');
    INSERT INTO push_devices (user_id, platform, token) VALUES (u_device, 'ios', 'tok-device');

    -- competitions
    PERFORM pg_temp.check_rule('competition that ends before it starts is rejected', '23514',
        format($f$INSERT INTO competitions (club_id, name, starts_on, ends_on, created_by_user_id) VALUES (%s, 'Bad', CURRENT_DATE + 10, CURRENT_DATE + 5, %s)$f$, c, u_admin));
    PERFORM pg_temp.check_rule('registration deadline after the start is rejected', '23514',
        format($f$INSERT INTO competitions (club_id, name, starts_on, registration_deadline, created_by_user_id) VALUES (%s, 'Bad', CURRENT_DATE + 10, CURRENT_DATE + 20, %s)$f$, c, u_admin));
    PERFORM pg_temp.check_rule('competition with a sport of another club is rejected', '23503',
        format($f$INSERT INTO competitions (club_id, sport_id, name, starts_on, created_by_user_id) VALUES (%s, %s, 'Bad', CURRENT_DATE + 10, %s)$f$, c, s_other, u_admin));
    PERFORM pg_temp.check_rule('competition with a sport of its own club is accepted', 'ok',
        format($f$INSERT INTO competitions (club_id, sport_id, name, starts_on, created_by_user_id) VALUES (%s, %s, 'Good', CURRENT_DATE + 10, %s)$f$, c, s, u_admin));
    PERFORM pg_temp.check_rule('competition without a sport is accepted', 'ok',
        format($f$INSERT INTO competitions (club_id, name, starts_on, created_by_user_id) VALUES (%s, 'Open to all', CURRENT_DATE + 10, %s)$f$, c, u_admin));
    PERFORM pg_temp.check_rule('competition for a club that does not exist is rejected', '23503',
        format($f$INSERT INTO competitions (club_id, name, starts_on, created_by_user_id) VALUES (-1, 'Nowhere', CURRENT_DATE + 10, %s)$f$, u_admin));
    PERFORM pg_temp.check_rule('competition created by an unknown user is rejected', '23503',
        format($f$INSERT INTO competitions (club_id, name, starts_on, created_by_user_id) VALUES (%s, 'Ghost', CURRENT_DATE + 10, -1)$f$, c));

    -- entries
    PERFORM pg_temp.check_rule('same member twice in one competition is rejected', '23505',
        format($f$INSERT INTO competition_entries (club_id, competition_id, member_id) VALUES (%s, %s, %s)$f$, c, cmp, m1));
    PERFORM pg_temp.check_rule('another member in the same competition is accepted', 'ok',
        format($f$INSERT INTO competition_entries (club_id, competition_id, member_id) VALUES (%s, %s, %s)$f$, c, cmp, m2));
    PERFORM pg_temp.check_rule('unknown entry status is rejected', '23514',
        format($f$INSERT INTO competition_entries (club_id, competition_id, member_id, status) VALUES (%s, %s, %s, 'won')$f$, c, cmp, m2));
    PERFORM pg_temp.check_rule('placement of zero is rejected', '23514',
        format($f$INSERT INTO competition_entries (club_id, competition_id, member_id, status, placement) VALUES (%s, %s, %s, 'competed', 0)$f$, c, cmp, m2));
    PERFORM pg_temp.check_rule('entry for a member of another club is rejected', '23503',
        format($f$INSERT INTO competition_entries (club_id, competition_id, member_id) VALUES (%s, %s, %s)$f$, other_club, cmp_other, m2));
    PERFORM pg_temp.check_rule('entry for a competition of another club is rejected', '23503',
        format($f$INSERT INTO competition_entries (club_id, competition_id, member_id) VALUES (%s, %s, %s)$f$, c, cmp_other, m2));
    PERFORM pg_temp.check_rule('deleting a competition removes its entries (cascade)', 'ok',
        format($f$DELETE FROM competitions WHERE id = %s$f$, cmp));

    -- notifications
    PERFORM pg_temp.check_rule('same notification key for the same recipient is rejected', '23505',
        format($f$INSERT INTO notifications (club_id, recipient_user_id, member_id, type, title, body, dedupe_key) VALUES (%s, %s, %s, 'medical_expiring', 't', 'b', 'medical_expiring:exam-1:7')$f$, c, u_guardian, m1));
    PERFORM pg_temp.check_rule('same notification key for a different recipient is accepted', 'ok',
        format($f$INSERT INTO notifications (club_id, recipient_user_id, member_id, type, title, body, dedupe_key) VALUES (%s, %s, %s, 'medical_expiring', 't', 'b', 'medical_expiring:exam-1:7')$f$, c, u_trainer, m1));
    PERFORM pg_temp.check_rule('another reminder threshold for the same recipient is accepted', 'ok',
        format($f$INSERT INTO notifications (club_id, recipient_user_id, member_id, type, title, body, dedupe_key) VALUES (%s, %s, %s, 'medical_expiring', 't', 'b', 'medical_expiring:exam-1:1')$f$, c, u_guardian, m1));
    PERFORM pg_temp.check_rule('unknown notification type is rejected', '23514',
        format($f$INSERT INTO notifications (club_id, recipient_user_id, type, title, body, dedupe_key) VALUES (%s, %s, 'spam', 't', 'b', 'k')$f$, c, u_guardian));
    PERFORM pg_temp.check_rule('notification about a member of another club is rejected', '23503',
        format($f$INSERT INTO notifications (club_id, recipient_user_id, member_id, type, title, body, dedupe_key) VALUES (%s, %s, %s, 'custom', 't', 'b', 'k2')$f$, other_club, u_guardian, m1));
    PERFORM pg_temp.check_rule('notification without a member is accepted', 'ok',
        format($f$INSERT INTO notifications (club_id, recipient_user_id, type, title, body, dedupe_key) VALUES (%s, %s, 'custom', 't', 'b', 'club-news:1')$f$, c, u_guardian));
    PERFORM pg_temp.check_rule('deleting a member removes notifications about them (cascade)', 'ok',
        format($f$DELETE FROM members WHERE id = %s$f$, m1));

    -- deliveries
    PERFORM pg_temp.check_rule('same channel twice for one notification is rejected', '23505',
        format($f$INSERT INTO notification_deliveries (notification_id, channel) VALUES (%s, 'push')$f$, n1));
    PERFORM pg_temp.check_rule('another channel for the same notification is accepted', 'ok',
        format($f$INSERT INTO notification_deliveries (notification_id, channel) VALUES (%s, 'email')$f$, n1));
    PERFORM pg_temp.check_rule('unknown delivery channel is rejected', '23514',
        format($f$INSERT INTO notification_deliveries (notification_id, channel) VALUES (%s, 'sms')$f$, n1));
    PERFORM pg_temp.check_rule('delivery marked sent without a sent time is rejected', '23514',
        format($f$INSERT INTO notification_deliveries (notification_id, channel, status) VALUES (%s, 'email', 'sent')$f$, n1));
    PERFORM pg_temp.check_rule('deleting a notification removes its deliveries (cascade)', 'ok',
        format($f$DELETE FROM notifications WHERE id = %s$f$, n1));

    -- push devices
    PERFORM pg_temp.check_rule('same device token twice is rejected', '23505',
        format($f$INSERT INTO push_devices (user_id, platform, token) VALUES (%s, 'android', 'tok-1')$f$, u_trainer));
    PERFORM pg_temp.check_rule('unknown device platform is rejected', '23514',
        format($f$INSERT INTO push_devices (user_id, platform, token) VALUES (%s, 'symbian', 'tok-2')$f$, u_trainer));
    PERFORM pg_temp.check_rule('deleting a user removes their devices (cascade)', 'ok',
        format($f$DELETE FROM app_users WHERE id = %s$f$, u_device));

    -- audit log
    PERFORM pg_temp.check_rule('audit entry with an IP address and details is accepted', 'ok',
        format($f$INSERT INTO audit_log (club_id, user_id, action, entity_type, entity_id, ip_address, details) VALUES (%s, %s, 'document.view', 'document', 1, '203.0.113.7'::inet, '{"reason":"check"}')$f$, c, u_admin));
    PERFORM pg_temp.check_rule('audit entry without an action is rejected', '23502',
        format($f$INSERT INTO audit_log (club_id, user_id, entity_type) VALUES (%s, %s, 'document')$f$, c, u_admin));
    PERFORM pg_temp.check_rule('audit entry for an unknown club is rejected', '23503',
        $f$INSERT INTO audit_log (club_id, action, entity_type) VALUES (-1, 'x', 'document')$f$);

    IF EXISTS (SELECT 1 FROM check_results WHERE NOT passed) THEN
        RAISE EXCEPTION '% of % integrity checks failed',
            (SELECT count(*) FROM check_results WHERE NOT passed), (SELECT count(*) FROM check_results);
    END IF;
    RAISE NOTICE 'all % integrity checks passed', (SELECT count(*) FROM check_results);
END $$;

ROLLBACK;
