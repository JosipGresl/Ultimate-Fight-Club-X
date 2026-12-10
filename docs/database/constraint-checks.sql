-- Ultimate Fight Club X: integrity checks for the database design
--
-- Tries 48 statements that must be rejected (overlapping membership periods, a payment
-- with the wrong amount, a medical exam pointing at another member's scan, a row of one
-- club referencing another club, ...) and a few that must be accepted, and prints PASS or
-- FAIL for each one. Every attempt runs in its own sub-transaction and is rolled back, so
-- nothing is changed in the database.
--
-- A rejected statement must fail with the expected SQLSTATE (23505 unique violation, 23514
-- check violation, 23503 foreign key violation, 23P01 exclusion violation, 23502 not-null
-- violation), so a rule cannot "pass" because something else went wrong. If any check
-- fails, the script ends with an error (exit code 3 with -v ON_ERROR_STOP=1), which is what
-- makes it usable in CI.
--
-- Prerequisites: schema.sql and demo-data.sql loaded into an empty database (the checks
-- use the demo members, identified by their test OIBs, and the demo club with id 1).
--
--     psql -U postgres -d ufcx -f constraint-checks.sql
--
-- Expected last line: passed = 48, total = 48.
--
-- Use it as a regression test: when the same schema is created through EF Core
-- migrations (with snake_case table and column names), run this file against that
-- database too. If every check passes, the migrations enforce the same rules as the
-- design in schema.sql.

-- Returns 'ok' when the statement is accepted, otherwise the SQLSTATE and the start of the
-- message (for example '23505 duplicate key value ...'). Every attempt is rolled back.
CREATE FUNCTION pg_temp.attempt(stmt text) RETURNS text LANGUAGE plpgsql AS $$
BEGIN
  BEGIN
    EXECUTE stmt;
    RAISE EXCEPTION 'rollback' USING ERRCODE = 'UF001';
  EXCEPTION WHEN OTHERS THEN
    IF SQLSTATE = 'UF001' THEN RETURN 'ok'; END IF;
    RETURN SQLSTATE || ' ' || left(SQLERRM, 90);
  END;
END $$;

CREATE TEMP TABLE results AS
SELECT label, expected, pg_temp.attempt(stmt) AS outcome
FROM (VALUES
-- ---------- membership periods ----------
('period overlapping a paid period is rejected', '23P01',
 $q$INSERT INTO membership_periods(club_id,member_id,plan_id,sports_count,valid_from,valid_until,amount_due,status)
    SELECT 1,(SELECT id FROM members WHERE oib='52601815906'),(SELECT id FROM fee_plans WHERE name='Two or more sports'),2,CURRENT_DATE,CURRENT_DATE+5,60,'paid'$q$),
('overlapping period is fine when it is cancelled', 'ok',
 $q$INSERT INTO membership_periods(club_id,member_id,plan_id,sports_count,valid_from,valid_until,amount_due,status)
    SELECT 1,(SELECT id FROM members WHERE oib='52601815906'),(SELECT id FROM fee_plans WHERE name='Two or more sports'),2,CURRENT_DATE,CURRENT_DATE+5,60,'cancelled'$q$),
('period directly after the pending one is accepted', 'ok',
 $q$INSERT INTO membership_periods(club_id,member_id,plan_id,sports_count,valid_from,valid_until,amount_due,status)
    SELECT 1,m.id,(SELECT id FROM fee_plans WHERE name='Two or more sports'),2,
           (SELECT max(valid_until)+1 FROM membership_periods WHERE member_id=m.id),
           (SELECT max(valid_until)+31 FROM membership_periods WHERE member_id=m.id),60,'pending'
    FROM members m WHERE oib='52601815906'$q$),
('period that ends before it starts is rejected', '23514',
 $q$INSERT INTO membership_periods(club_id,member_id,plan_id,sports_count,valid_from,valid_until,amount_due,status)
    SELECT 1,(SELECT id FROM members WHERE oib='60913909966'),(SELECT id FROM fee_plans WHERE name='One sport'),1,CURRENT_DATE,CURRENT_DATE-1,50,'pending'$q$),
-- ---------- payments ----------
('payment with a different amount than the period is rejected', '23503',
 $q$WITH p AS (INSERT INTO membership_periods(club_id,member_id,plan_id,sports_count,valid_from,valid_until,amount_due,status)
        SELECT 1,m.id,(SELECT id FROM fee_plans WHERE name='One sport'),1,CURRENT_DATE,CURRENT_DATE+29,50,'pending'
        FROM members m WHERE m.oib='60913909966' RETURNING id, club_id)
    INSERT INTO payments(club_id,membership_period_id,amount,method,status,paid_at,recorded_by_user_id)
    SELECT club_id,id,40,'cash','succeeded',now(),(SELECT id FROM app_users WHERE email='trainer1@example.test') FROM p$q$),
('second succeeded payment for the same period is rejected', '23505',
 $q$INSERT INTO payments(club_id,membership_period_id,amount,method,status,paid_at,recorded_by_user_id)
    SELECT 1,p.id,50,'cash','succeeded',now(),(SELECT id FROM app_users WHERE email='trainer1@example.test')
    FROM membership_periods p JOIN members m ON m.id=p.member_id WHERE m.oib='83016613185'$q$),
('card payment without provider is rejected', '23514',
 $q$INSERT INTO payments(club_id,membership_period_id,amount,method,status)
    SELECT 1,p.id,60,'card','failed' FROM membership_periods p JOIN members m ON m.id=p.member_id
    WHERE m.oib='52601815906' AND p.status='pending'$q$),
('cash payment without recorded_by is rejected', '23514',
 $q$INSERT INTO payments(club_id,membership_period_id,amount,method,status,paid_at)
    SELECT 1,p.id,60,'cash','succeeded',now() FROM membership_periods p JOIN members m ON m.id=p.member_id
    WHERE m.oib='52601815906' AND p.status='pending'$q$),
('succeeded payment without paid_at is rejected', '23514',
 $q$UPDATE payments SET paid_at=NULL WHERE provider_payment_id='demo_pay_0001'$q$),
('same provider payment id twice is rejected', '23505',
 $q$INSERT INTO payments(club_id,membership_period_id,amount,method,provider,provider_payment_id,status)
    SELECT 1,p.id,60,'card','demo-provider','demo_pay_0001','failed' FROM membership_periods p
    JOIN members m ON m.id=p.member_id WHERE m.oib='52601815906' AND p.status='pending'$q$),
('period amount cannot change once a payment exists', '23503',
 $q$UPDATE membership_periods SET amount_due=55 WHERE status='paid'$q$),
('duplicate webhook event is rejected', '23505',
 $q$INSERT INTO payment_provider_events(provider,event_id,event_type,payload) VALUES ('demo-provider','evt_demo_0001','payment.succeeded','{}')$q$),
-- ---------- fee plans ----------
('plan overlapping the one-sport plan is rejected', '23P01',
 $q$INSERT INTO fee_plans(club_id,name,min_sports,max_sports,amount,valid_from) VALUES (1,'Dup',1,1,45,DATE '2025-01-01')$q$),
('plan overlapping the open-ended multi-sport plan is rejected', '23P01',
 $q$INSERT INTO fee_plans(club_id,name,min_sports,max_sports,amount,valid_from) VALUES (1,'Dup2',3,5,70,DATE '2025-01-01')$q$),
('older plan for the same sports in a past date range is accepted', 'ok',
 $q$INSERT INTO fee_plans(club_id,name,min_sports,max_sports,amount,valid_from,valid_until) VALUES (1,'Old',1,1,40,DATE '2023-01-01',DATE '2023-12-31')$q$),
-- ---------- documents, consents, exams ----------
('consent pointing at another member''s document is rejected', '23503',
 $q$INSERT INTO member_consents(club_id,member_id,kind,signed_on,document_id,recorded_by_user_id)
    SELECT 1,(SELECT id FROM members WHERE oib='60913909966'),'member',CURRENT_DATE,
           (SELECT id FROM documents WHERE kind='member_consent'),(SELECT id FROM app_users WHERE email='trainer1@example.test')$q$),
('guardian consent pointing at a member-consent document is rejected', '23503',
 $q$INSERT INTO member_consents(club_id,member_id,kind,signed_on,signed_by_name,document_id,recorded_by_user_id)
    SELECT 1,m.id,'guardian',CURRENT_DATE,'Someone',(SELECT id FROM documents WHERE kind='member_consent'),
           (SELECT id FROM app_users WHERE email='trainer1@example.test') FROM members m WHERE oib='52601815906'$q$),
('guardian consent without signer name is rejected', '23514',
 $q$INSERT INTO member_consents(club_id,member_id,kind,signed_on,recorded_by_user_id)
    SELECT 1,m.id,'guardian',CURRENT_DATE,(SELECT id FROM app_users WHERE email='trainer1@example.test') FROM members m WHERE oib='60913909966'$q$),
('consent without a scan (migrated member) is accepted', 'ok',
 $q$INSERT INTO member_consents(club_id,member_id,kind,signed_on,recorded_by_user_id)
    SELECT 1,m.id,'member',CURRENT_DATE,(SELECT id FROM app_users WHERE email='trainer1@example.test') FROM members m WHERE oib='60913909966'$q$),
('medical exam pointing at another member''s scan is rejected', '23503',
 $q$INSERT INTO medical_exams(club_id,member_id,performed_on,valid_until,document_id,recorded_by_user_id)
    SELECT 1,m.id,CURRENT_DATE,CURRENT_DATE+365,(SELECT id FROM documents WHERE kind='medical_exam' AND member_id=(SELECT id FROM members WHERE oib='52601815906')),
           (SELECT id FROM app_users WHERE email='trainer1@example.test') FROM members m WHERE oib='60913909966'$q$),
('medical exam pointing at a consent scan is rejected', '23503',
 $q$INSERT INTO medical_exams(club_id,member_id,performed_on,valid_until,document_id,recorded_by_user_id)
    SELECT 1,m.id,CURRENT_DATE,CURRENT_DATE+365,(SELECT id FROM documents WHERE kind='member_consent'),
           (SELECT id FROM app_users WHERE email='trainer1@example.test') FROM members m WHERE oib='52601815906'$q$),
('new scan plus exam that uses it is accepted', 'ok',
 $q$WITH d AS (INSERT INTO documents(club_id,member_id,kind,storage_key,content_type,size_bytes,uploaded_by_user_id)
        SELECT 1,m.id,'medical_exam','demo/test/new.jpg','image/jpeg',1000,(SELECT id FROM app_users WHERE email='trainer1@example.test')
        FROM members m WHERE oib='60913909966' RETURNING id,club_id,member_id)
    INSERT INTO medical_exams(club_id,member_id,performed_on,valid_until,document_id,recorded_by_user_id)
    SELECT club_id,member_id,CURRENT_DATE,CURRENT_DATE+365,id,(SELECT id FROM app_users WHERE email='trainer1@example.test') FROM d$q$),
('exam valid_until not after performed_on is rejected', '23514',
 $q$INSERT INTO medical_exams(club_id,member_id,performed_on,valid_until,recorded_by_user_id)
    SELECT 1,m.id,CURRENT_DATE,CURRENT_DATE,(SELECT id FROM app_users WHERE email='trainer1@example.test') FROM members m WHERE oib='60913909966'$q$),
('document with a GIF content type is rejected', '23514',
 $q$INSERT INTO documents(club_id,member_id,kind,storage_key,content_type,size_bytes,uploaded_by_user_id)
    SELECT 1,m.id,'medical_exam','demo/test/x.gif','image/gif',1000,(SELECT id FROM app_users WHERE email='trainer1@example.test') FROM members m WHERE oib='60913909966'$q$),
('document larger than 20 MB is rejected', '23514',
 $q$INSERT INTO documents(club_id,member_id,kind,storage_key,content_type,size_bytes,uploaded_by_user_id)
    SELECT 1,m.id,'medical_exam','demo/test/big.jpg','image/jpeg',21000000,(SELECT id FROM app_users WHERE email='trainer1@example.test') FROM members m WHERE oib='60913909966'$q$),
-- ---------- roles and links ----------
('trainer assignment for a user without the trainer role is rejected', '23503',
 $q$INSERT INTO group_trainers(club_id,group_id,user_id)
    SELECT 1,(SELECT id FROM training_groups WHERE name='Kickbox'),(SELECT id FROM app_users WHERE email='marko@example.test')$q$),
('guardian link for an account without the guardian role is rejected', '23503',
 $q$INSERT INTO member_user_links(club_id,member_id,user_id,access_as)
    SELECT 1,(SELECT id FROM members WHERE oib='83016613185'),(SELECT id FROM app_users WHERE email='marko@example.test'),'guardian'$q$),
('second account as "the member" for the same member is rejected', '23505',
 $q$INSERT INTO member_user_links(club_id,member_id,user_id,access_as)
    SELECT 1,(SELECT id FROM members WHERE oib='52601815906'),(SELECT id FROM app_users WHERE email='petra@example.test'),'member'$q$),
('duplicate e-mail differing only in case is rejected', '23505',
 $q$INSERT INTO app_users(email,password_hash,display_name) VALUES ('MARKO@example.test','x','Dup')$q$),
('invitation for role member without a member is rejected', '23514',
 $q$INSERT INTO invitations(club_id,email,role,token_hash,invited_by_user_id,expires_at)
    VALUES (1,'a@example.test','member',repeat('b',64),(SELECT id FROM app_users WHERE email='admin@example.test'),now()+interval '1 day')$q$),
('invitation for a trainer is accepted', 'ok',
 $q$INSERT INTO invitations(club_id,email,role,token_hash,invited_by_user_id,expires_at)
    VALUES (1,'t@example.test','trainer',repeat('c',64),(SELECT id FROM app_users WHERE email='admin@example.test'),now()+interval '1 day')$q$),
-- ---------- members and groups ----------
('same member active twice in the same group is rejected', '23505',
 $q$INSERT INTO group_memberships(club_id,group_id,member_id,joined_on)
    SELECT 1,(SELECT id FROM training_groups WHERE name='BJJ'),(SELECT id FROM members WHERE oib='52601815906'),CURRENT_DATE$q$),
('same member in a second group is accepted', 'ok',
 $q$INSERT INTO group_memberships(club_id,group_id,member_id,joined_on)
    SELECT 1,(SELECT id FROM training_groups WHERE name='Kickbox'),(SELECT id FROM members WHERE oib='52601815906'),CURRENT_DATE$q$),
('duplicate OIB in the same club is rejected', '23505',
 $q$INSERT INTO members(club_id,full_name,oib,date_of_birth,joined_on) VALUES (1,'Copy','52601815906',DATE '2000-01-01',CURRENT_DATE)$q$),
('malformed OIB is rejected', '23514',
 $q$INSERT INTO members(club_id,full_name,oib,date_of_birth,joined_on) VALUES (1,'Bad','12345',DATE '2000-01-01',CURRENT_DATE)$q$),
('member without birth date is rejected unless anonymised', '23514',
 $q$INSERT INTO members(club_id,full_name,joined_on) VALUES (1,'No DOB',CURRENT_DATE)$q$),
('anonymised member without personal data is accepted', 'ok',
 $q$INSERT INTO members(club_id,full_name,joined_on,anonymized_at) VALUES (1,'Anonymised member',CURRENT_DATE,now())$q$),
('row of club 2 cannot reference a member of club 1', '23503',
 $q$WITH c AS (INSERT INTO clubs(name) VALUES ('Other club') RETURNING id),
         s AS (INSERT INTO sports(club_id,name) SELECT id,'X' FROM c RETURNING club_id,id),
         g AS (INSERT INTO training_groups(club_id,sport_id,name) SELECT club_id,id,'G' FROM s RETURNING club_id,id)
    INSERT INTO group_memberships(club_id,group_id,member_id,joined_on)
    SELECT club_id,id,(SELECT id FROM members WHERE oib='52601815906'),CURRENT_DATE FROM g$q$),
-- ---------- deleting ----------
('deleting a member with payments and documents is rejected', '23503',
 $q$DELETE FROM members WHERE oib='52601815906'$q$),
('deleting a member with a medical exam is rejected', '23503',
 $q$DELETE FROM members WHERE oib='60913909966'$q$),
('deleting a member without payments or documents works (cascades)', 'ok',
 $q$DELETE FROM members WHERE oib='94821993514'$q$),
-- ---------- notifications ----------
('duplicate notification for the same recipient and key is rejected', '23505',
 $q$INSERT INTO notifications(club_id,recipient_user_id,member_id,type,title,body,dedupe_key)
    SELECT 1,(SELECT id FROM app_users WHERE email='petra@example.test'),(SELECT id FROM members WHERE oib='83016613185'),
           'medical_expiring','t','b',(SELECT dedupe_key FROM notifications WHERE recipient_user_id=(SELECT id FROM app_users WHERE email='petra@example.test') LIMIT 1)$q$),
('same key for a different recipient is accepted', 'ok',
 $q$INSERT INTO notifications(club_id,recipient_user_id,member_id,type,title,body,dedupe_key)
    SELECT 1,(SELECT id FROM app_users WHERE email='trainer2@example.test'),(SELECT id FROM members WHERE oib='83016613185'),
           'medical_expiring','t','b',(SELECT dedupe_key FROM notifications WHERE recipient_user_id=(SELECT id FROM app_users WHERE email='petra@example.test') LIMIT 1)$q$),
('delivery marked sent without a sent time is rejected', '23514',
 $q$UPDATE notification_deliveries SET sent_at=NULL WHERE status='sent'$q$),
('unknown notification type is rejected', '23514',
 $q$INSERT INTO notifications(club_id,recipient_user_id,type,title,body,dedupe_key)
    SELECT 1,(SELECT id FROM app_users WHERE email='petra@example.test'),'spam','t','b','k'$q$),
-- ---------- competitions ----------
('competition that ends before it starts is rejected', '23514',
 $q$INSERT INTO competitions(club_id,name,starts_on,ends_on,created_by_user_id)
    VALUES (1,'Bad',CURRENT_DATE+10,CURRENT_DATE+5,(SELECT id FROM app_users WHERE email='admin@example.test'))$q$),
('registration deadline after the start is rejected', '23514',
 $q$INSERT INTO competitions(club_id,name,starts_on,registration_deadline,created_by_user_id)
    VALUES (1,'Bad',CURRENT_DATE+10,CURRENT_DATE+20,(SELECT id FROM app_users WHERE email='admin@example.test'))$q$),
('same member twice in one competition is rejected', '23505',
 $q$INSERT INTO competition_entries(club_id,competition_id,member_id)
    SELECT 1,(SELECT id FROM competitions WHERE name LIKE 'Demo Open%'),(SELECT id FROM members WHERE oib='52601815906')$q$)
) AS t(label, expected, stmt);

SELECT CASE WHEN split_part(outcome, ' ', 1) = expected THEN 'PASS' ELSE 'FAIL' END AS verdict,
       label, expected, outcome AS got
FROM results ORDER BY 1 DESC, 2;

SELECT count(*) FILTER (WHERE split_part(outcome, ' ', 1) = expected) AS passed,
       count(*) AS total FROM results;

-- Make the script fail (exit code 3 with ON_ERROR_STOP) when any check failed.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM results WHERE split_part(outcome, ' ', 1) <> expected) THEN
        RAISE EXCEPTION '% of % integrity checks failed',
            (SELECT count(*) FROM results WHERE split_part(outcome, ' ', 1) <> expected),
            (SELECT count(*) FROM results);
    END IF;
END $$;
