# Database model (v2)

The multi-user version of Ultimate Fight Club X keeps its data in **PostgreSQL**, created from **EF Core migrations** (`UfcX.Api/Data/Migrations`). It has 26 tables and one view. [`schema.sql`](schema.sql) is the readable reference of the same design and [`demo-data.sql`](demo-data.sql) loads a small fictional club to try it out.

The database enforces as many rules as it reasonably can (overlapping memberships, payment amounts, scans that belong to another member, ...), and a regression suite of 152 checks proves it. The suite runs in CI on every Pull Request. See [Integrity checks](#integrity-checks).

## What the model supports

| Need from the club | Tables |
|---|---|
| Members log in and see their own screen | `app_users`, `club_user_roles`, `member_user_links`, view `v_member_status` |
| Competitions list | `competitions`, `competition_entries` |
| Membership and medical exam expiry highlighted | `membership_periods`, `medical_exams`, view `v_member_status` |
| Notify trainers and members when something expires | `notifications`, `notification_deliveries`, `push_devices`, `club_settings` |
| Trainer uploads photos of documents (adult consent, guardian consent for minors, medical exam) | `documents`, `member_consents`, `medical_exams` |
| Members pay the membership in the app | `fee_plans`, `membership_periods`, `payments`, `payment_provider_events` |
| A member can train several sports at once | `sports`, `training_groups`, `group_memberships` |
| 50 EUR for one sport, 60 EUR for several, one month | `fee_plans` (effective-dated), `membership_periods` (price snapshot) |
| Medical exam is valid for a year | `club_settings.medical_validity_months`, `medical_exams.valid_until` |

## Diagrams

Every table carries a `club_id` and the foreign keys include it, so a row of one club can never point at a row of another club. The diagrams show only the main columns.

### People, accounts and access

A member is a person in the club and does not need an account. An account is linked to a member as the member themself or as a guardian (a parent can have several children).

```mermaid
erDiagram
    clubs ||--|| club_settings : "has"
    clubs ||--o{ members : "has"
    clubs ||--o{ club_user_roles : "grants"
    app_users ||--o{ club_user_roles : "holds"
    members ||--o{ member_user_links : "visible to"
    app_users ||--o{ member_user_links : "acts as"
    clubs ||--o{ invitations : "sends"
    members |o--o{ invitations : "for"
    app_users ||--o{ invitations : "invited by"

    clubs {
        bigint id PK
        varchar name
    }
    club_settings {
        bigint club_id PK, FK
        varchar timezone
        char currency
        smallint medical_validity_months
        smallint_array membership_reminder_days
        smallint_array medical_reminder_days
    }
    app_users {
        bigint id PK
        varchar email
        text password_hash
        varchar display_name
        boolean is_active
    }
    club_user_roles {
        bigint club_id PK, FK
        bigint user_id PK, FK
        varchar role PK
    }
    members {
        bigint id PK
        bigint club_id FK
        varchar full_name
        char oib
        date date_of_birth
        date joined_on
        date left_on
        varchar membership_category
        timestamptz anonymized_at
    }
    member_user_links {
        bigint member_id PK, FK
        bigint user_id PK, FK
        varchar access_as
    }
    invitations {
        bigint id PK
        bigint club_id FK
        varchar email
        varchar role
        bigint member_id FK
        char token_hash
        bigint invited_by_user_id FK
        timestamptz expires_at
        timestamptz accepted_at
    }
```

Roles are `admin`, `trainer`, `member` and `guardian`, per club. `access_as` is `member` or `guardian` and the database checks that the account really holds that role in the club.

### Sports, groups, sessions and attendance

The price depends on the number of distinct **sports** a member trains, not on groups: "MMA beginners" plus "MMA advanced" is still one sport.

```mermaid
erDiagram
    sports ||--o{ training_groups : "contains"
    training_groups ||--o{ group_memberships : "has members"
    members ||--o{ group_memberships : "joins"
    training_groups ||--o{ group_trainers : "led by"
    app_users ||--o{ group_trainers : "trains"
    training_groups ||--o{ training_sessions : "holds"
    app_users |o--o{ training_sessions : "leads"
    training_sessions ||--o{ attendance : "records"
    members ||--o{ attendance : "attends"

    sports {
        bigint id PK
        bigint club_id FK
        varchar name
        boolean is_active
    }
    training_groups {
        bigint id PK
        bigint club_id FK
        bigint sport_id FK
        varchar name
        boolean is_active
    }
    group_memberships {
        bigint id PK
        bigint member_id FK
        bigint group_id FK
        date joined_on
        date left_on
    }
    group_trainers {
        bigint group_id PK, FK
        bigint user_id PK, FK
        varchar role
    }
    training_sessions {
        bigint id PK
        bigint group_id FK
        bigint trainer_user_id FK
        timestamptz starts_at
        timestamptz ends_at
    }
    attendance {
        bigint id PK
        bigint session_id FK
        bigint member_id FK
        varchar status
    }
```

### Fees and payments

```mermaid
erDiagram
    members ||--o{ membership_periods : "covered by"
    fee_plans ||--o{ membership_periods : "priced by"
    membership_periods ||--o{ payments : "settled by"
    payments |o--o{ payment_provider_events : "reported by"
    app_users |o--o{ payments : "pays or records"

    fee_plans {
        bigint id PK
        bigint club_id FK
        varchar name
        smallint min_sports
        smallint max_sports
        numeric amount
        smallint period_months
        date valid_from
        date valid_until
    }
    membership_periods {
        bigint id PK
        bigint member_id FK
        bigint plan_id FK
        smallint sports_count
        date valid_from
        date valid_until
        numeric amount_due
        varchar status
    }
    payments {
        bigint id PK
        bigint membership_period_id FK
        numeric amount
        varchar method
        varchar provider
        varchar provider_payment_id
        varchar status
        timestamptz paid_at
        bigint payer_user_id FK
        bigint recorded_by_user_id FK
    }
    payment_provider_events {
        bigint id PK
        varchar provider
        varchar event_id
        varchar event_type
        bigint payment_id FK
        jsonb payload
        timestamptz processed_at
    }
```

### Documents, consents and medical exams

Only metadata is stored here. The photo or PDF lives in private object storage.

```mermaid
erDiagram
    members ||--o{ documents : "has"
    members ||--o{ member_consents : "gave"
    members ||--o{ medical_exams : "had"
    documents |o--o{ member_consents : "scan of"
    documents |o--o{ medical_exams : "scan of"

    documents {
        bigint id PK
        bigint member_id FK
        varchar kind
        text storage_key
        varchar content_type
        integer size_bytes
        char sha256
        bigint uploaded_by_user_id FK
        timestamptz deleted_at
    }
    member_consents {
        bigint id PK
        bigint member_id FK
        varchar kind
        date signed_on
        varchar signed_by_name
        date revoked_on
        bigint document_id FK
        varchar document_kind
    }
    medical_exams {
        bigint id PK
        bigint member_id FK
        date performed_on
        date valid_until
        bigint document_id FK
        varchar document_kind
    }
```

`document_kind` is a generated column (`member_consent`, `guardian_consent` or `medical_exam`). The composite foreign key over `(club_id, member_id, document_id, document_kind)` forces a scan to belong to the **same member** and to be of the **matching kind**.

### Competitions, notifications and audit

```mermaid
erDiagram
    sports |o--o{ competitions : "in"
    competitions ||--o{ competition_entries : "has"
    members ||--o{ competition_entries : "enters"
    app_users ||--o{ notifications : "receives"
    members |o--o{ notifications : "about"
    notifications ||--o{ notification_deliveries : "sent through"
    app_users ||--o{ push_devices : "owns"
    clubs |o--o{ audit_log : "in"
    app_users |o--o{ audit_log : "does"

    competitions {
        bigint id PK
        bigint club_id FK
        bigint sport_id FK
        varchar name
        varchar location
        date starts_on
        date ends_on
        date registration_deadline
        boolean is_published
    }
    competition_entries {
        bigint id PK
        bigint competition_id FK
        bigint member_id FK
        varchar status
        varchar category
        smallint placement
    }
    notifications {
        bigint id PK
        bigint recipient_user_id FK
        bigint member_id FK
        varchar type
        varchar title
        date related_date
        varchar dedupe_key
        timestamptz read_at
    }
    notification_deliveries {
        bigint id PK
        bigint notification_id FK
        varchar channel
        varchar status
        smallint attempts
        timestamptz sent_at
    }
    push_devices {
        bigint id PK
        bigint user_id FK
        varchar platform
        text token
        boolean is_active
    }
    audit_log {
        bigint id PK
        bigint club_id FK
        bigint user_id FK
        varchar action
        varchar entity_type
        bigint entity_id
        timestamptz occurred_at
        inet ip_address
    }
```

## Rules and who enforces them

| Rule | Enforced by |
|---|---|
| The price is chosen by the number of distinct sports the member trains | API picks the plan; the database guarantees there is only one plan per number of sports on any date |
| A membership period is one month and its dates are inclusive | API calculates it; the database checks `valid_until >= valid_from` |
| Non-cancelled periods of one member never overlap | Database (exclusion constraint) |
| A payment is exactly the amount due of its period | Database (composite foreign key) |
| A period has at most one pending or succeeded payment | Database (partial unique index) |
| A webhook event is processed once | Database (unique provider and event id) |
| A scan belongs to the same member and matches the consent or exam kind | Database (composite foreign keys over a generated column) |
| An adult needs their own consent and a minor needs a guardian consent | API and view `v_member_status`; the database requires a signer name on guardian consents |
| A medical exam is valid until `performed_on` plus the club's validity months | API calculates it; the database checks `valid_until > performed_on` |
| Only a user with the trainer role can be a group trainer | Database (foreign key through a generated role column) |
| One account acts as "the member" for at most one member | Database (partial unique indexes and role foreign key) |
| A club's rows never reference another club's rows | Database (composite foreign keys) and API authorisation |
| A reminder is not sent twice | Database (unique recipient and dedupe key); the job inserts with `ON CONFLICT DO NOTHING` |
| Who may see which data | API only. The database cannot know who is asking |
| A member with payments or documents cannot be deleted | Database (restrict); the API offers anonymisation instead |

## Flows

### Online payment

The mobile app never talks to the payment provider's servers directly and never sees card data. The provider hosts the checkout; the database only stores its reference.

```mermaid
sequenceDiagram
    actor Member as Member or guardian
    participant App as Mobile app
    participant API as Web API
    participant DB as PostgreSQL
    participant PSP as Payment provider

    Member->>App: Tap Pay membership
    App->>API: Start payment for a member
    API->>DB: Count distinct sports and pick the fee plan
    API->>DB: Insert membership period (pending) and payment (pending)
    API->>PSP: Create checkout session for the amount due
    PSP-->>API: Checkout URL and payment reference
    API-->>App: Checkout URL
    App->>PSP: Member pays on the provider page
    PSP->>API: Webhook payment succeeded
    API->>DB: Insert provider event (unique per provider and event id)
    API->>DB: Mark payment succeeded and period paid in one transaction
    API->>DB: Insert notification payment succeeded
    API-->>App: Push notification
    Note over API,DB: If the payment fails or expires, the payment is failed and the period is cancelled, so it stops blocking a new attempt
```

Cash payments recorded by a trainer create the period and the payment in one transaction with status `paid` and `succeeded`.

### Expiry reminders

```mermaid
flowchart TD
    Job["Daily job"] --> Find["Find memberships and medical exams that expire in the days configured in club_settings"]
    Find --> Recipients["Recipients: the member account, guardian accounts and the trainers of the member's groups"]
    Recipients --> Insert["Insert one notification per recipient with a dedupe key (ON CONFLICT DO NOTHING)"]
    Insert --> Deliver["Create deliveries for push and e-mail and send them"]
    Deliver --> Retry["Failed deliveries stay failed and are retried"]
```

The dedupe key names the thing that expires, for example `medical_expiring:exam-17:7`, not the member. Next year's exam gets a new id and therefore new keys, so its reminders are not suppressed by this year's.

## Data protection

This is a technical description, not legal advice. The club is the data controller and should confirm the points below, with a person who knows data protection law, before real members' data is used.

- **Health data.** A scan of a medical exam is health data, a special category under the GDPR. Who may view it (for example admins and the trainers of the member's groups) and the legal basis have to be agreed with the club. Every access should be written to `audit_log`.
- **Minimisation.** For a medical exam only the dates and the scan are stored, never a diagnosis or findings. A consent stores a date and the signer's name.
- **Files.** Scans are stored in private object storage, served through the API only after an authorisation check, never through public links.
- **Card data** never reaches this system.
- **Minors.** A guardian consent is required and parents get their own accounts.
- **Deleting and anonymising.** A member with payments or documents cannot be deleted. Anonymising means: delete the member's documents (the files first, then the rows), delete notifications about the member, overwrite the name, OIB, date of birth and other personal fields, and set `anonymized_at`. Payments and attendance stay without personal data. How long payment records must be kept has to be confirmed with the club's accountant.
- **Audit log.** Keep personal data out of its `details` column.

## Integrity checks

The checks try to break every rule above and confirm that the database refuses. A rejected statement must fail with the expected SQLSTATE (unique, check, foreign key, exclusion or not-null violation), so a rule cannot pass because something else went wrong. Any failing check makes the script exit with an error, which is what makes it usable in CI.

| File | Checks |
|---|---|
| `constraint-checks.sql` (needs `demo-data.sql`) | 48 |
| `checks/accounts-and-attendance.sql` | 18 |
| `checks/fees-and-payments.sql` | 28 |
| `checks/documents-and-medical.sql` | 26 |
| `checks/engagement-and-audit.sql` | 32 |

Run them against a local database:

```
docker run --name ufcx-db -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=ufcx -p 5432:5432 -d postgres:16
docker exec ufcx-db psql -U postgres -c "CREATE DATABASE ufcx_dev"
dotnet ef database update --project UfcX.Api

docker cp docs/database ufcx-db:/tmp/database
docker exec ufcx-db psql -U postgres -d ufcx_dev -v ON_ERROR_STOP=1 -f /tmp/database/demo-data.sql
docker exec ufcx-db psql -U postgres -d ufcx_dev -v ON_ERROR_STOP=1 -f /tmp/database/constraint-checks.sql
```

The files in `checks/` are run the same way. The GitHub Actions job `Migrations and integrity checks` does all of this on every Pull Request.

## Moving the data from the first version (SQLite)

| First version | Second version |
|---|---|
| `Member.Group` (text) | A sport, a training group and a `group_memberships` row |
| `Member.GuardianName` and `GuardianConsent` | A guardian row in `member_consents` with `signed_by_name` and no scan yet |
| `Payment` (date, amount, `ValidUntil`) | One `membership_periods` row and one cash `payments` row. The old `ValidUntil` is one day later than the new inclusive end date, so subtract a day. A payment for several months becomes one period of that length |
| `Attendance` (member and date) | A `training_sessions` row for the member's group on that date, plus an `attendance` row |

Do not import real member data until the data protection points above are settled.

## Open questions

- What happens when a member adds a second sport in the middle of a month: an extra charge or the new price from the next month?
- May minors log in themselves, or only their guardians? The model supports both.
- Which payment provider, and how are card payments fiscalised? To be asked of the club's accountant.
- Who may open the medical exam scans?
- May a member train with an expired medical exam or without a consent, or does the app only warn?
- Are honorary members free of charge?
