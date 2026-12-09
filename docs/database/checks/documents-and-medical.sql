-- Integrity checks for the fourth slice of the database: documents, consents and
-- medical exams.
--
-- Everything runs inside one transaction that is rolled back at the end, and every check
-- runs in its own sub-transaction, so the database is left untouched. Each rule prints
-- PASS or FAIL as a NOTICE.
--
--     psql -U postgres -d ufcx_dev -f documents-and-medical.sql
--
-- Temporary scaffolding: once all tables exist, constraint-checks.sql covers the whole
-- design and this file can be deleted.

CREATE FUNCTION pg_temp.check_rule(label text, expect_ok boolean, stmt text) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    outcome text;
BEGIN
    BEGIN
        EXECUTE stmt;
        RAISE EXCEPTION 'OK_ROLLBACK';
    EXCEPTION WHEN OTHERS THEN
        IF SQLERRM = 'OK_ROLLBACK' THEN
            outcome := 'ok';
        ELSE
            outcome := 'error: ' || left(SQLERRM, 90);
        END IF;
    END;
    RAISE NOTICE '% | % | %',
        CASE WHEN (expect_ok AND outcome = 'ok') OR (NOT expect_ok AND outcome LIKE 'error:%')
             THEN 'PASS' ELSE 'FAIL' END,
        label, outcome;
END $$;

BEGIN;

DO $$
DECLARE
    c BIGINT; other_club BIGINT;
    u BIGINT;
    m1 BIGINT; m2 BIGINT; m3 BIGINT;
    d_consent1 BIGINT; d_guardian2 BIGINT; d_medical1 BIGINT; d_unused BIGINT;
    consent2 BIGINT;
BEGIN
    INSERT INTO clubs (name) VALUES ('Check club') RETURNING id INTO c;
    INSERT INTO clubs (name) VALUES ('Other club') RETURNING id INTO other_club;
    INSERT INTO app_users (email, password_hash, display_name) VALUES ('trainer@docs.test', 'x', 'Trainer') RETURNING id INTO u;

    INSERT INTO members (club_id, full_name, date_of_birth, joined_on) VALUES (c, 'Member 1', DATE '2000-01-01', CURRENT_DATE) RETURNING id INTO m1;
    INSERT INTO members (club_id, full_name, date_of_birth, joined_on) VALUES (c, 'Member 2', CURRENT_DATE - 3650, CURRENT_DATE) RETURNING id INTO m2;
    INSERT INTO members (club_id, full_name, date_of_birth, joined_on) VALUES (c, 'Member 3', DATE '2002-01-01', CURRENT_DATE) RETURNING id INTO m3;

    INSERT INTO documents (club_id, member_id, kind, storage_key, content_type, size_bytes, uploaded_by_user_id)
        VALUES (c, m1, 'member_consent', 'chk/m1/consent.jpg', 'image/jpeg', 1000, u) RETURNING id INTO d_consent1;
    INSERT INTO documents (club_id, member_id, kind, storage_key, content_type, size_bytes, uploaded_by_user_id)
        VALUES (c, m2, 'guardian_consent', 'chk/m2/guardian.jpg', 'image/jpeg', 1000, u) RETURNING id INTO d_guardian2;
    INSERT INTO documents (club_id, member_id, kind, storage_key, content_type, size_bytes, uploaded_by_user_id)
        VALUES (c, m1, 'medical_exam', 'chk/m1/medical.jpg', 'image/jpeg', 1000, u) RETURNING id INTO d_medical1;
    INSERT INTO documents (club_id, member_id, kind, storage_key, content_type, size_bytes, uploaded_by_user_id)
        VALUES (c, m3, 'medical_exam', 'chk/m3/unused.jpg', 'image/jpeg', 1000, u) RETURNING id INTO d_unused;

    INSERT INTO member_consents (club_id, member_id, kind, signed_on, signed_by_name, document_id, recorded_by_user_id)
        VALUES (c, m2, 'guardian', CURRENT_DATE - 30, 'Guardian Demo', d_guardian2, u) RETURNING id INTO consent2;
    INSERT INTO medical_exams (club_id, member_id, performed_on, valid_until, document_id, recorded_by_user_id)
        VALUES (c, m1, CURRENT_DATE - 5, CURRENT_DATE + 360, d_medical1, u);

    -- consents
    PERFORM pg_temp.check_rule('consent pointing at another member''s document is rejected', false,
        format($f$INSERT INTO member_consents (club_id, member_id, kind, signed_on, document_id, recorded_by_user_id) VALUES (%s, %s, 'member', CURRENT_DATE, %s, %s)$f$, c, m3, d_consent1, u));
    PERFORM pg_temp.check_rule('guardian consent pointing at a member-consent document is rejected', false,
        format($f$INSERT INTO member_consents (club_id, member_id, kind, signed_on, signed_by_name, document_id, recorded_by_user_id) VALUES (%s, %s, 'guardian', CURRENT_DATE, 'Someone', %s, %s)$f$, c, m1, d_consent1, u));
    PERFORM pg_temp.check_rule('member consent pointing at a medical scan is rejected', false,
        format($f$INSERT INTO member_consents (club_id, member_id, kind, signed_on, document_id, recorded_by_user_id) VALUES (%s, %s, 'member', CURRENT_DATE, %s, %s)$f$, c, m1, d_medical1, u));
    PERFORM pg_temp.check_rule('member consent with the member''s own consent scan is accepted', true,
        format($f$INSERT INTO member_consents (club_id, member_id, kind, signed_on, document_id, recorded_by_user_id) VALUES (%s, %s, 'member', CURRENT_DATE, %s, %s)$f$, c, m1, d_consent1, u));
    PERFORM pg_temp.check_rule('consent without a scan (migrated member) is accepted', true,
        format($f$INSERT INTO member_consents (club_id, member_id, kind, signed_on, recorded_by_user_id) VALUES (%s, %s, 'member', CURRENT_DATE, %s)$f$, c, m3, u));
    PERFORM pg_temp.check_rule('guardian consent without the signer name is rejected', false,
        format($f$INSERT INTO member_consents (club_id, member_id, kind, signed_on, recorded_by_user_id) VALUES (%s, %s, 'guardian', CURRENT_DATE, %s)$f$, c, m3, u));
    PERFORM pg_temp.check_rule('consent revoked before it was signed is rejected', false,
        format($f$INSERT INTO member_consents (club_id, member_id, kind, signed_on, revoked_on, recorded_by_user_id) VALUES (%s, %s, 'member', CURRENT_DATE, CURRENT_DATE - 1, %s)$f$, c, m3, u));
    PERFORM pg_temp.check_rule('unknown consent kind is rejected', false,
        format($f$INSERT INTO member_consents (club_id, member_id, kind, signed_on, recorded_by_user_id) VALUES (%s, %s, 'parent', CURRENT_DATE, %s)$f$, c, m3, u));
    PERFORM pg_temp.check_rule('changing the kind of a consent that has a scan attached is rejected', false,
        format($f$UPDATE member_consents SET kind = 'member' WHERE id = %s$f$, consent2));

    -- medical exams
    PERFORM pg_temp.check_rule('exam pointing at another member''s scan is rejected', false,
        format($f$INSERT INTO medical_exams (club_id, member_id, performed_on, valid_until, document_id, recorded_by_user_id) VALUES (%s, %s, CURRENT_DATE, CURRENT_DATE + 365, %s, %s)$f$, c, m3, d_medical1, u));
    PERFORM pg_temp.check_rule('exam pointing at a consent scan of the same member is rejected', false,
        format($f$INSERT INTO medical_exams (club_id, member_id, performed_on, valid_until, document_id, recorded_by_user_id) VALUES (%s, %s, CURRENT_DATE, CURRENT_DATE + 365, %s, %s)$f$, c, m1, d_consent1, u));
    PERFORM pg_temp.check_rule('exam with the member''s own medical scan is accepted', true,
        format($f$INSERT INTO medical_exams (club_id, member_id, performed_on, valid_until, document_id, recorded_by_user_id) VALUES (%s, %s, CURRENT_DATE - 400, CURRENT_DATE - 35, %s, %s)$f$, c, m1, d_medical1, u));
    PERFORM pg_temp.check_rule('new scan and an exam that uses it in one statement is accepted', true,
        format($f$WITH d AS (INSERT INTO documents (club_id, member_id, kind, storage_key, content_type, size_bytes, uploaded_by_user_id) VALUES (%s, %s, 'medical_exam', 'chk/m3/new.jpg', 'image/jpeg', 1000, %s) RETURNING id, club_id, member_id) INSERT INTO medical_exams (club_id, member_id, performed_on, valid_until, document_id, recorded_by_user_id) SELECT club_id, member_id, CURRENT_DATE, CURRENT_DATE + 365, id, %s FROM d$f$, c, m3, u, u));
    PERFORM pg_temp.check_rule('exam without a scan is accepted', true,
        format($f$INSERT INTO medical_exams (club_id, member_id, performed_on, valid_until, recorded_by_user_id) VALUES (%s, %s, CURRENT_DATE, CURRENT_DATE + 365, %s)$f$, c, m3, u));
    PERFORM pg_temp.check_rule('exam that is valid until the day it was performed is rejected', false,
        format($f$INSERT INTO medical_exams (club_id, member_id, performed_on, valid_until, recorded_by_user_id) VALUES (%s, %s, CURRENT_DATE, CURRENT_DATE, %s)$f$, c, m3, u));
    PERFORM pg_temp.check_rule('two exams of one member on the same day are rejected', false,
        format($f$INSERT INTO medical_exams (club_id, member_id, performed_on, valid_until, recorded_by_user_id) VALUES (%s, %s, CURRENT_DATE - 5, CURRENT_DATE + 360, %s)$f$, c, m1, u));

    -- documents
    PERFORM pg_temp.check_rule('document with a GIF content type is rejected', false,
        format($f$INSERT INTO documents (club_id, member_id, kind, storage_key, content_type, size_bytes, uploaded_by_user_id) VALUES (%s, %s, 'medical_exam', 'chk/x.gif', 'image/gif', 1000, %s)$f$, c, m3, u));
    PERFORM pg_temp.check_rule('document with an iPhone HEIC photo is accepted', true,
        format($f$INSERT INTO documents (club_id, member_id, kind, storage_key, content_type, size_bytes, uploaded_by_user_id) VALUES (%s, %s, 'medical_exam', 'chk/x.heic', 'image/heic', 2500000, %s)$f$, c, m3, u));
    PERFORM pg_temp.check_rule('document larger than 20 MB is rejected', false,
        format($f$INSERT INTO documents (club_id, member_id, kind, storage_key, content_type, size_bytes, uploaded_by_user_id) VALUES (%s, %s, 'medical_exam', 'chk/big.jpg', 'image/jpeg', 21000000, %s)$f$, c, m3, u));
    PERFORM pg_temp.check_rule('empty document is rejected', false,
        format($f$INSERT INTO documents (club_id, member_id, kind, storage_key, content_type, size_bytes, uploaded_by_user_id) VALUES (%s, %s, 'medical_exam', 'chk/empty.jpg', 'image/jpeg', 0, %s)$f$, c, m3, u));
    PERFORM pg_temp.check_rule('unknown document kind is rejected', false,
        format($f$INSERT INTO documents (club_id, member_id, kind, storage_key, content_type, size_bytes, uploaded_by_user_id) VALUES (%s, %s, 'passport', 'chk/p.jpg', 'image/jpeg', 1000, %s)$f$, c, m3, u));
    PERFORM pg_temp.check_rule('two documents with the same storage key are rejected', false,
        format($f$INSERT INTO documents (club_id, member_id, kind, storage_key, content_type, size_bytes, uploaded_by_user_id) VALUES (%s, %s, 'medical_exam', 'chk/m1/medical.jpg', 'image/jpeg', 1000, %s)$f$, c, m3, u));
    PERFORM pg_temp.check_rule('document of a member from another club is rejected', false,
        format($f$INSERT INTO documents (club_id, member_id, kind, storage_key, content_type, size_bytes, uploaded_by_user_id) VALUES (%s, %s, 'medical_exam', 'chk/other.jpg', 'image/jpeg', 1000, %s)$f$, other_club, m1, u));

    -- deleting
    PERFORM pg_temp.check_rule('deleting a member who has documents is rejected', false,
        format($f$DELETE FROM members WHERE id = %s$f$, m1));
    PERFORM pg_temp.check_rule('deleting a document that a consent uses is rejected', false,
        format($f$DELETE FROM documents WHERE id = %s$f$, d_guardian2));
    PERFORM pg_temp.check_rule('deleting a document that nothing uses is accepted', true,
        format($f$DELETE FROM documents WHERE id = %s$f$, d_unused));
END $$;

ROLLBACK;
