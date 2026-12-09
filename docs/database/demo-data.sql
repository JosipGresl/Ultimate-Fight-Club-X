-- Ultimate Fight Club X: demo data for schema.sql
--
-- EVERYTHING HERE IS FICTIONAL. Names, e-mail addresses (reserved .test domain), OIBs
-- (generated test numbers that belong to nobody), password hashes and file keys are
-- placeholders. Dates are relative to today, so the demo always shows the same
-- situations: something expiring soon, something expired, something pending.
--
-- Run after schema.sql on an empty database:
--     psql -U postgres -d ufcx -f demo-data.sql

DO $$
DECLARE
    v_club BIGINT;
    u_admin BIGINT; u_trainer1 BIGINT; u_trainer2 BIGINT; u_member BIGINT; u_guardian BIGINT;
    s_mma BIGINT; s_bjj BIGINT; s_kick BIGINT;
    g_mma_beg BIGINT; g_mma_adv BIGINT; g_bjj BIGINT; g_kick BIGINT; g_kids BIGINT;
    m1 BIGINT; m2 BIGINT; m3 BIGINT; m4 BIGINT;
    d_consent1 BIGINT; d_consent2 BIGINT; d_medical1 BIGINT; d_medical2 BIGINT;
    plan_one BIGINT; plan_multi BIGINT;
    p1 BIGINT; p2 BIGINT; p3 BIGINT;
    c_upcoming BIGINT; c_past BIGINT;
    sess1 BIGINT; sess2 BIGINT;
    n_guardian BIGINT; n_trainer BIGINT;
    p1_until DATE;
    e_m2 BIGINT;
BEGIN
    -- Club and settings -------------------------------------------------------
    INSERT INTO clubs (name) VALUES ('Demo Fight Club') RETURNING id INTO v_club;
    INSERT INTO club_settings (club_id) VALUES (v_club);

    -- Accounts ----------------------------------------------------------------
    INSERT INTO app_users (email, password_hash, display_name, email_confirmed_at)
        VALUES ('admin@example.test', 'DEMO-NOT-A-REAL-HASH', 'Ana Demo (admin)', now())
        RETURNING id INTO u_admin;
    INSERT INTO app_users (email, password_hash, display_name, email_confirmed_at)
        VALUES ('trainer1@example.test', 'DEMO-NOT-A-REAL-HASH', 'Tomo Demo (trainer)', now())
        RETURNING id INTO u_trainer1;
    INSERT INTO app_users (email, password_hash, display_name, email_confirmed_at)
        VALUES ('trainer2@example.test', 'DEMO-NOT-A-REAL-HASH', 'Sara Demo (trainer)', now())
        RETURNING id INTO u_trainer2;
    INSERT INTO app_users (email, password_hash, display_name, email_confirmed_at)
        VALUES ('marko@example.test', 'DEMO-NOT-A-REAL-HASH', 'Marko Demo', now())
        RETURNING id INTO u_member;
    INSERT INTO app_users (email, password_hash, display_name, email_confirmed_at)
        VALUES ('petra@example.test', 'DEMO-NOT-A-REAL-HASH', 'Petra Demo (guardian)', now())
        RETURNING id INTO u_guardian;

    INSERT INTO club_user_roles (club_id, user_id, role) VALUES
        (v_club, u_admin, 'admin'),
        (v_club, u_trainer1, 'trainer'),
        (v_club, u_trainer2, 'trainer'),
        (v_club, u_member, 'member'),
        (v_club, u_guardian, 'guardian');

    -- Sports, groups, trainers ------------------------------------------------
    INSERT INTO sports (club_id, name) VALUES (v_club, 'MMA') RETURNING id INTO s_mma;
    INSERT INTO sports (club_id, name) VALUES (v_club, 'BJJ') RETURNING id INTO s_bjj;
    INSERT INTO sports (club_id, name) VALUES (v_club, 'Kickbox') RETURNING id INTO s_kick;

    INSERT INTO training_groups (club_id, sport_id, name) VALUES (v_club, s_mma, 'MMA - beginners') RETURNING id INTO g_mma_beg;
    INSERT INTO training_groups (club_id, sport_id, name) VALUES (v_club, s_mma, 'MMA - advanced') RETURNING id INTO g_mma_adv;
    INSERT INTO training_groups (club_id, sport_id, name) VALUES (v_club, s_bjj, 'BJJ') RETURNING id INTO g_bjj;
    INSERT INTO training_groups (club_id, sport_id, name) VALUES (v_club, s_bjj, 'BJJ - kids') RETURNING id INTO g_kids;
    INSERT INTO training_groups (club_id, sport_id, name) VALUES (v_club, s_kick, 'Kickbox') RETURNING id INTO g_kick;

    INSERT INTO group_trainers (club_id, group_id, user_id) VALUES
        (v_club, g_mma_beg, u_trainer1),
        (v_club, g_mma_adv, u_trainer1),
        (v_club, g_bjj, u_trainer1),
        (v_club, g_kids, u_trainer1),
        (v_club, g_kick, u_trainer2);

    -- Members -----------------------------------------------------------------
    -- m1: adult, two sports (MMA + BJJ), paid, medical valid, consent on file
    INSERT INTO members (club_id, full_name, oib, date_of_birth, joined_on, membership_category)
        VALUES (v_club, 'Marko Demo', '52601815906', DATE '1995-04-12', CURRENT_DATE - 200, 'Regular')
        RETURNING id INTO m1;
    -- m2: minor, membership and medical expire soon
    INSERT INTO members (club_id, full_name, oib, date_of_birth, joined_on, membership_category)
        VALUES (v_club, 'Luka Demo', '83016613185', CURRENT_DATE - 12 * 365, CURRENT_DATE - 400, 'Junior')
        RETURNING id INTO m2;
    -- m3: adult who never paid, medical expired, no consent
    INSERT INTO members (club_id, full_name, oib, date_of_birth, joined_on, membership_category)
        VALUES (v_club, 'Ivana Demo', '60913909966', DATE '1999-09-30', CURRENT_DATE - 60, 'Regular')
        RETURNING id INTO m3;
    -- m4: left the club
    INSERT INTO members (club_id, full_name, oib, date_of_birth, joined_on, left_on, membership_category)
        VALUES (v_club, 'Nikola Demo', '94821993514', DATE '1990-01-05', CURRENT_DATE - 400, CURRENT_DATE - 40, 'Regular')
        RETURNING id INTO m4;

    INSERT INTO group_memberships (club_id, group_id, member_id, joined_on) VALUES
        (v_club, g_mma_adv, m1, CURRENT_DATE - 200),
        (v_club, g_bjj, m1, CURRENT_DATE - 150),
        (v_club, g_kids, m2, CURRENT_DATE - 400),
        (v_club, g_kick, m3, CURRENT_DATE - 60);
    INSERT INTO group_memberships (club_id, group_id, member_id, joined_on, left_on)
        VALUES (v_club, g_mma_beg, m4, CURRENT_DATE - 400, CURRENT_DATE - 40);

    -- Who can log in for whom
    INSERT INTO member_user_links (club_id, member_id, user_id, access_as) VALUES
        (v_club, m1, u_member, 'member'),
        (v_club, m2, u_guardian, 'guardian');

    INSERT INTO invitations (club_id, email, role, member_id, token_hash, invited_by_user_id, expires_at)
        VALUES (v_club, 'ivana@example.test', 'member', m3,
                repeat('a', 64), u_trainer2, now() + INTERVAL '7 days');

    -- Documents, consents, medical exams ----------------------------------------
    INSERT INTO documents (club_id, member_id, kind, storage_key, original_filename, content_type, size_bytes, uploaded_by_user_id)
        VALUES (v_club, m1, 'member_consent', 'demo/club-1/member-' || m1 || '/consent.jpg', 'consent.jpg', 'image/jpeg', 812345, u_trainer1)
        RETURNING id INTO d_consent1;
    INSERT INTO documents (club_id, member_id, kind, storage_key, original_filename, content_type, size_bytes, uploaded_by_user_id)
        VALUES (v_club, m2, 'guardian_consent', 'demo/club-1/member-' || m2 || '/guardian-consent.heic', 'IMG_0412.HEIC', 'image/heic', 2412345, u_trainer1)
        RETURNING id INTO d_consent2;
    INSERT INTO documents (club_id, member_id, kind, storage_key, original_filename, content_type, size_bytes, uploaded_by_user_id)
        VALUES (v_club, m1, 'medical_exam', 'demo/club-1/member-' || m1 || '/medical.jpg', 'medical.jpg', 'image/jpeg', 954321, u_trainer1)
        RETURNING id INTO d_medical1;
    INSERT INTO documents (club_id, member_id, kind, storage_key, original_filename, content_type, size_bytes, uploaded_by_user_id)
        VALUES (v_club, m2, 'medical_exam', 'demo/club-1/member-' || m2 || '/medical.pdf', 'medical.pdf', 'application/pdf', 154321, u_trainer1)
        RETURNING id INTO d_medical2;

    INSERT INTO member_consents (club_id, member_id, kind, signed_on, document_id, recorded_by_user_id)
        VALUES (v_club, m1, 'member', CURRENT_DATE - 300, d_consent1, u_trainer1);
    INSERT INTO member_consents (club_id, member_id, kind, signed_on, signed_by_name, document_id, recorded_by_user_id)
        VALUES (v_club, m2, 'guardian', CURRENT_DATE - 390, 'Petra Demo', d_consent2, u_trainer1);

    -- m1: valid for another ~200 days; m2: expires in 6 days; m3: expired 10 days ago, no scan
    INSERT INTO medical_exams (club_id, member_id, performed_on, valid_until, document_id, recorded_by_user_id)
        VALUES (v_club, m1, CURRENT_DATE - 165, (CURRENT_DATE - 165 + INTERVAL '1 year')::date, d_medical1, u_trainer1);
    INSERT INTO medical_exams (club_id, member_id, performed_on, valid_until, document_id, recorded_by_user_id)
        VALUES (v_club, m2, CURRENT_DATE - 359, (CURRENT_DATE - 359 + INTERVAL '1 year')::date, d_medical2, u_trainer1)
        RETURNING id INTO e_m2;
    INSERT INTO medical_exams (club_id, member_id, performed_on, valid_until, recorded_by_user_id)
        VALUES (v_club, m3, CURRENT_DATE - 375, (CURRENT_DATE - 375 + INTERVAL '1 year')::date, u_trainer2);

    -- Fees ------------------------------------------------------------------------
    INSERT INTO fee_plans (club_id, name, min_sports, max_sports, amount, valid_from)
        VALUES (v_club, 'One sport', 1, 1, 50.00, DATE '2024-01-01') RETURNING id INTO plan_one;
    INSERT INTO fee_plans (club_id, name, min_sports, max_sports, amount, valid_from)
        VALUES (v_club, 'Two or more sports', 2, NULL, 60.00, DATE '2024-01-01') RETURNING id INTO plan_multi;

    -- m1: paid online (two sports -> 60 EUR); renewal for the next month is in progress
    INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status)
        VALUES (v_club, m1, plan_multi, 2, CURRENT_DATE - 10,
                (CURRENT_DATE - 10 + INTERVAL '1 month' - INTERVAL '1 day')::date, 60.00, 'paid')
        RETURNING id, valid_until INTO p1, p1_until;
    INSERT INTO payments (club_id, membership_period_id, amount, method, provider, provider_payment_id,
                          status, paid_at, payer_user_id)
        VALUES (v_club, p1, 60.00, 'card', 'demo-provider', 'demo_pay_0001',
                'succeeded', now() - INTERVAL '10 days', u_member);

    INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status)
        VALUES (v_club, m1, plan_multi, 2, p1_until + 1,
                (p1_until + 1 + INTERVAL '1 month' - INTERVAL '1 day')::date, 60.00, 'pending')
        RETURNING id INTO p3;
    INSERT INTO payments (club_id, membership_period_id, amount, method, provider, provider_payment_id,
                          status, payer_user_id)
        VALUES (v_club, p3, 60.00, 'card', 'demo-provider', 'demo_pay_0002', 'pending', u_member);

    -- m2: paid in cash at the club (one sport -> 50 EUR), expires in a few days
    INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status)
        VALUES (v_club, m2, plan_one, 1, CURRENT_DATE - 27,
                (CURRENT_DATE - 27 + INTERVAL '1 month' - INTERVAL '1 day')::date, 50.00, 'paid')
        RETURNING id INTO p2;
    INSERT INTO payments (club_id, membership_period_id, amount, method, status, paid_at, recorded_by_user_id)
        VALUES (v_club, p2, 50.00, 'cash', 'succeeded', now() - INTERVAL '27 days', u_trainer1);

    INSERT INTO payment_provider_events (provider, event_id, event_type, payload, processed_at)
        VALUES ('demo-provider', 'evt_demo_0001', 'payment.succeeded',
                '{"payment_id":"demo_pay_0001","amount":"60.00"}', now() - INTERVAL '10 days');

    -- Training sessions and attendance --------------------------------------------
    INSERT INTO training_sessions (club_id, group_id, trainer_user_id, starts_at, ends_at)
        VALUES (v_club, g_mma_adv, u_trainer1, now() - INTERVAL '2 days', now() - INTERVAL '2 days' + INTERVAL '90 minutes')
        RETURNING id INTO sess1;
    INSERT INTO training_sessions (club_id, group_id, trainer_user_id, starts_at, ends_at)
        VALUES (v_club, g_bjj, u_trainer1, now() - INTERVAL '1 day', now() - INTERVAL '1 day' + INTERVAL '90 minutes')
        RETURNING id INTO sess2;
    INSERT INTO attendance (club_id, session_id, member_id, status, recorded_by_user_id) VALUES
        (v_club, sess1, m1, 'present', u_trainer1),
        (v_club, sess2, m1, 'present', u_trainer1);

    -- Competitions -----------------------------------------------------------------
    INSERT INTO competitions (club_id, sport_id, name, location, starts_on, ends_on, registration_deadline,
                              is_published, created_by_user_id)
        VALUES (v_club, s_mma, 'Demo Open (upcoming)', 'Demo City', CURRENT_DATE + 30, CURRENT_DATE + 31,
                CURRENT_DATE + 14, TRUE, u_admin)
        RETURNING id INTO c_upcoming;
    INSERT INTO competitions (club_id, sport_id, name, location, starts_on, ends_on, is_published, created_by_user_id)
        VALUES (v_club, s_bjj, 'Demo Cup (past)', 'Demo Town', CURRENT_DATE - 60, CURRENT_DATE - 59, TRUE, u_admin)
        RETURNING id INTO c_past;
    INSERT INTO competitions (club_id, name, starts_on, is_published, created_by_user_id)
        VALUES (v_club, 'Draft event (not visible to members)', CURRENT_DATE + 90, FALSE, u_admin);

    INSERT INTO competition_entries (club_id, competition_id, member_id, status, category) VALUES
        (v_club, c_upcoming, m1, 'registered', '-77 kg'),
        (v_club, c_upcoming, m3, 'registered', '-65 kg');
    INSERT INTO competition_entries (club_id, competition_id, member_id, status, category, placement, result_note)
        VALUES (v_club, c_past, m1, 'competed', 'Blue belt', 2, 'Lost the final on points');

    -- Notifications: what the daily job would have created for m2's medical exam.
    -- The dedupe key names the exam (not the member), so next year's exam gets new keys
    -- and its reminders are not suppressed by this year's ---
    INSERT INTO notifications (club_id, recipient_user_id, member_id, type, title, body, related_date, dedupe_key)
        VALUES (v_club, u_guardian, m2, 'medical_expiring',
                'Medical exam expires soon',
                'The medical exam of Luka Demo expires in 6 days.',
                (CURRENT_DATE - 359 + INTERVAL '1 year')::date,
                'medical_expiring:exam-' || e_m2 || ':7')
        RETURNING id INTO n_guardian;
    INSERT INTO notifications (club_id, recipient_user_id, member_id, type, title, body, related_date, dedupe_key)
        VALUES (v_club, u_trainer1, m2, 'medical_expiring',
                'Medical exam expires soon',
                'The medical exam of Luka Demo (BJJ - kids) expires in 6 days.',
                (CURRENT_DATE - 359 + INTERVAL '1 year')::date,
                'medical_expiring:exam-' || e_m2 || ':7')
        RETURNING id INTO n_trainer;

    INSERT INTO notification_deliveries (notification_id, channel, status, attempts, sent_at) VALUES
        (n_guardian, 'push', 'sent', 1, now()),
        (n_guardian, 'email', 'pending', 0, NULL),
        (n_trainer, 'push', 'failed', 3, NULL);
    UPDATE notification_deliveries SET last_error = 'Device token no longer valid'
        WHERE notification_id = n_trainer AND channel = 'push';

    INSERT INTO push_devices (user_id, platform, token, last_seen_at)
        VALUES (u_guardian, 'android', 'demo-token-guardian', now());

    -- Audit ------------------------------------------------------------------------
    INSERT INTO audit_log (club_id, user_id, action, entity_type, entity_id, details)
        VALUES (v_club, u_trainer1, 'document.view', 'document', d_medical2, '{"reason":"check before training"}');
END $$;
