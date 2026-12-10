-- Integrity checks for the third slice of the database: fee plans, membership periods,
-- payments and payment provider events.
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
--     psql -U postgres -d ufcx_dev -f fees-and-payments.sql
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
    u_trainer BIGINT;
    plan_one BIGINT; plan_multi BIGINT; plan_other BIGINT;
    m1 BIGINT; m2 BIGINT; m3 BIGINT;
    p1 BIGINT; p_unpaid BIGINT;
    pay1 BIGINT;
BEGIN
    INSERT INTO clubs (name) VALUES ('Check club') RETURNING id INTO c;
    INSERT INTO clubs (name) VALUES ('Other club') RETURNING id INTO other_club;
    INSERT INTO app_users (email, password_hash, display_name) VALUES ('trainer@fees.test', 'x', 'Trainer') RETURNING id INTO u_trainer;

    INSERT INTO members (club_id, full_name, date_of_birth, joined_on) VALUES (c, 'Member 1', DATE '2000-01-01', CURRENT_DATE) RETURNING id INTO m1;
    INSERT INTO members (club_id, full_name, date_of_birth, joined_on) VALUES (c, 'Member 2', DATE '2001-01-01', CURRENT_DATE) RETURNING id INTO m2;
    INSERT INTO members (club_id, full_name, date_of_birth, joined_on) VALUES (c, 'Member 3', DATE '2002-01-01', CURRENT_DATE) RETURNING id INTO m3;

    INSERT INTO fee_plans (club_id, name, min_sports, max_sports, amount, valid_from) VALUES (c, 'One sport', 1, 1, 50, DATE '2024-01-01') RETURNING id INTO plan_one;
    INSERT INTO fee_plans (club_id, name, min_sports, max_sports, amount, valid_from) VALUES (c, 'Two or more sports', 2, NULL, 60, DATE '2024-01-01') RETURNING id INTO plan_multi;
    INSERT INTO fee_plans (club_id, name, min_sports, max_sports, amount, valid_from) VALUES (other_club, 'Other club plan', 1, NULL, 10, DATE '2024-01-01') RETURNING id INTO plan_other;

    -- m1: a paid period with a succeeded card payment
    INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status)
        VALUES (c, m1, plan_multi, 2, CURRENT_DATE - 10, CURRENT_DATE + 19, 60, 'paid') RETURNING id INTO p1;
    INSERT INTO payments (club_id, membership_period_id, amount, method, provider, provider_payment_id, status, paid_at)
        VALUES (c, p1, 60, 'card', 'chk-provider', 'chk_pay_1', 'succeeded', now()) RETURNING id INTO pay1;
    -- m2: a pending period that has no payment yet
    INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status)
        VALUES (c, m2, plan_one, 1, CURRENT_DATE, CURRENT_DATE + 29, 50, 'pending') RETURNING id INTO p_unpaid;
    INSERT INTO payment_provider_events (provider, event_id, event_type, payload) VALUES ('chk-provider', 'evt_chk_1', 'payment.succeeded', '{}');

    -- membership periods
    PERFORM pg_temp.check_rule('period overlapping a paid period of the same member is rejected', '23P01',
        format($f$INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status) VALUES (%s, %s, %s, 2, CURRENT_DATE, CURRENT_DATE + 5, 60, 'paid')$f$, c, m1, plan_multi));
    PERFORM pg_temp.check_rule('period overlapping a pending period of the same member is rejected', '23P01',
        format($f$INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status) VALUES (%s, %s, %s, 1, CURRENT_DATE + 10, CURRENT_DATE + 40, 50, 'pending')$f$, c, m2, plan_one));
    PERFORM pg_temp.check_rule('overlapping period is accepted when it is cancelled', 'ok',
        format($f$INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status) VALUES (%s, %s, %s, 2, CURRENT_DATE, CURRENT_DATE + 5, 60, 'cancelled')$f$, c, m1, plan_multi));
    PERFORM pg_temp.check_rule('period starting the day after the previous one ends is accepted', 'ok',
        format($f$INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status) VALUES (%s, %s, %s, 2, CURRENT_DATE + 20, CURRENT_DATE + 49, 60, 'pending')$f$, c, m1, plan_multi));
    PERFORM pg_temp.check_rule('the same dates for a different member are accepted', 'ok',
        format($f$INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status) VALUES (%s, %s, %s, 2, CURRENT_DATE - 10, CURRENT_DATE + 19, 60, 'paid')$f$, c, m3, plan_multi));
    PERFORM pg_temp.check_rule('period that ends before it starts is rejected', '23514',
        format($f$INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status) VALUES (%s, %s, %s, 1, CURRENT_DATE + 100, CURRENT_DATE + 90, 50, 'pending')$f$, c, m3, plan_one));
    PERFORM pg_temp.check_rule('period with zero sports is rejected', '23514',
        format($f$INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status) VALUES (%s, %s, %s, 0, CURRENT_DATE + 100, CURRENT_DATE + 129, 50, 'pending')$f$, c, m3, plan_one));
    PERFORM pg_temp.check_rule('unknown period status is rejected', '23514',
        format($f$INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status) VALUES (%s, %s, %s, 1, CURRENT_DATE + 100, CURRENT_DATE + 129, 50, 'active')$f$, c, m3, plan_one));
    PERFORM pg_temp.check_rule('period for a member of another club is rejected', '23503',
        format($f$INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status) VALUES (%s, %s, %s, 1, CURRENT_DATE + 100, CURRENT_DATE + 129, 10, 'pending')$f$, other_club, m3, plan_other));
    PERFORM pg_temp.check_rule('period using a fee plan of another club is rejected', '23503',
        format($f$INSERT INTO membership_periods (club_id, member_id, plan_id, sports_count, valid_from, valid_until, amount_due, status) VALUES (%s, %s, %s, 1, CURRENT_DATE + 100, CURRENT_DATE + 129, 10, 'pending')$f$, c, m3, plan_other));

    -- fee plans
    PERFORM pg_temp.check_rule('plan overlapping the one-sport plan is rejected', '23P01',
        format($f$INSERT INTO fee_plans (club_id, name, min_sports, max_sports, amount, valid_from) VALUES (%s, 'Dup', 1, 1, 45, DATE '2025-01-01')$f$, c));
    PERFORM pg_temp.check_rule('plan overlapping the open-ended multi-sport plan is rejected', '23P01',
        format($f$INSERT INTO fee_plans (club_id, name, min_sports, max_sports, amount, valid_from) VALUES (%s, 'Dup2', 3, 5, 70, DATE '2025-01-01')$f$, c));
    PERFORM pg_temp.check_rule('older plan for the same sports in a past date range is accepted', 'ok',
        format($f$INSERT INTO fee_plans (club_id, name, min_sports, max_sports, amount, valid_from, valid_until) VALUES (%s, 'Old', 1, 1, 40, DATE '2023-01-01', DATE '2023-12-31')$f$, c));
    PERFORM pg_temp.check_rule('plan with max sports below min sports is rejected', '23514',
        format($f$INSERT INTO fee_plans (club_id, name, min_sports, max_sports, amount, valid_from) VALUES (%s, 'Bad', 3, 2, 70, DATE '2022-01-01')$f$, c));
    PERFORM pg_temp.check_rule('plan with a zero price is rejected', '23514',
        format($f$INSERT INTO fee_plans (club_id, name, min_sports, max_sports, amount, valid_from, valid_until) VALUES (%s, 'Free', 1, 1, 0, DATE '2021-01-01', DATE '2021-12-31')$f$, c));

    -- payments
    PERFORM pg_temp.check_rule('payment with a different amount than the period is rejected', '23503',
        format($f$INSERT INTO payments (club_id, membership_period_id, amount, method, status, paid_at, recorded_by_user_id) VALUES (%s, %s, 40, 'cash', 'succeeded', now(), %s)$f$, c, p_unpaid, u_trainer));
    PERFORM pg_temp.check_rule('cash payment for exactly the amount due is accepted', 'ok',
        format($f$INSERT INTO payments (club_id, membership_period_id, amount, method, status, paid_at, recorded_by_user_id) VALUES (%s, %s, 50, 'cash', 'succeeded', now(), %s)$f$, c, p_unpaid, u_trainer));
    PERFORM pg_temp.check_rule('second succeeded payment for an already paid period is rejected', '23505',
        format($f$INSERT INTO payments (club_id, membership_period_id, amount, method, status, paid_at, recorded_by_user_id) VALUES (%s, %s, 60, 'cash', 'succeeded', now(), %s)$f$, c, p1, u_trainer));
    PERFORM pg_temp.check_rule('a failed attempt followed by a new pending attempt is accepted', 'ok',
        format($f$WITH failed AS (INSERT INTO payments (club_id, membership_period_id, amount, method, provider, status, failure_reason) VALUES (%s, %s, 50, 'card', 'chk-provider', 'failed', 'declined') RETURNING id) INSERT INTO payments (club_id, membership_period_id, amount, method, provider, status) VALUES (%s, %s, 50, 'card', 'chk-provider', 'pending')$f$, c, p_unpaid, c, p_unpaid));
    PERFORM pg_temp.check_rule('card payment without a provider is rejected', '23514',
        format($f$INSERT INTO payments (club_id, membership_period_id, amount, method, status) VALUES (%s, %s, 50, 'card', 'failed')$f$, c, p_unpaid));
    PERFORM pg_temp.check_rule('cash payment without the person who recorded it is rejected', '23514',
        format($f$INSERT INTO payments (club_id, membership_period_id, amount, method, status, paid_at) VALUES (%s, %s, 50, 'cash', 'succeeded', now())$f$, c, p_unpaid));
    PERFORM pg_temp.check_rule('succeeded payment without a paid time is rejected', '23514',
        format($f$UPDATE payments SET paid_at = NULL WHERE id = %s$f$, pay1));
    PERFORM pg_temp.check_rule('refunded payment without a paid time is rejected', '23514',
        format($f$INSERT INTO payments (club_id, membership_period_id, amount, method, provider, status) VALUES (%s, %s, 50, 'card', 'chk-provider', 'refunded')$f$, c, p_unpaid));
    PERFORM pg_temp.check_rule('unknown payment method is rejected', '23514',
        format($f$INSERT INTO payments (club_id, membership_period_id, amount, method, status) VALUES (%s, %s, 50, 'crypto', 'failed')$f$, c, p_unpaid));
    PERFORM pg_temp.check_rule('same provider payment id twice is rejected', '23505',
        format($f$INSERT INTO payments (club_id, membership_period_id, amount, method, provider, provider_payment_id, status) VALUES (%s, %s, 50, 'card', 'chk-provider', 'chk_pay_1', 'failed')$f$, c, p_unpaid));
    PERFORM pg_temp.check_rule('amount due of a period with a payment cannot be changed', '23503',
        format($f$UPDATE membership_periods SET amount_due = 55 WHERE id = %s$f$, p1));

    -- webhook events
    PERFORM pg_temp.check_rule('the same webhook event delivered twice is rejected', '23505',
        $f$INSERT INTO payment_provider_events (provider, event_id, event_type, payload) VALUES ('chk-provider', 'evt_chk_1', 'payment.succeeded', '{}')$f$);
    PERFORM pg_temp.check_rule('webhook event for another provider with the same id is accepted', 'ok',
        $f$INSERT INTO payment_provider_events (provider, event_id, event_type, payload) VALUES ('other-provider', 'evt_chk_1', 'payment.succeeded', '{}')$f$);

    IF EXISTS (SELECT 1 FROM check_results WHERE NOT passed) THEN
        RAISE EXCEPTION '% of % integrity checks failed',
            (SELECT count(*) FROM check_results WHERE NOT passed), (SELECT count(*) FROM check_results);
    END IF;
    RAISE NOTICE 'all % integrity checks passed', (SELECT count(*) FROM check_results);
END $$;

ROLLBACK;
