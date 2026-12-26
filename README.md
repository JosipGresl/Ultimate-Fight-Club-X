# Ultimate Fight Club X

An app for running a combat sports club: members, training groups, attendance, membership fees, medical exams, consents and competitions. An **Android app** in .NET MAUI talks to an **ASP.NET Core Web API** with **PostgreSQL**. I built it on my own, for the club I train at.

![CI](https://github.com/JosipGresl/Ultimate-Fight-Club-X/actions/workflows/ci.yml/badge.svg)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![.NET MAUI](https://img.shields.io/badge/.NET%20MAUI-Android-1E3A5F)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-16-336791)
![Status](https://img.shields.io/badge/status-pilot-orange)

> **Status:** ready for a trial with made-up data. Before real members are entered, the club has to settle the points under [Data protection](#data-protection). Everything shown in this repository is fictional.

## Contents

- [Why this project](#why-this-project)
- [Features](#features)
- [Who can do what](#who-can-do-what)
- [Architecture](#architecture)
- [Database (ER diagram)](#database-er-diagram)
- [Class diagram](#class-diagram)
- [Sequence diagrams](#sequence-diagrams)
- [Security](#security)
- [Technical decisions](#technical-decisions)
- [Run it locally](#run-it-locally)
- [Tests](#tests)
- [Put it on a server](#put-it-on-a-server)
- [Data protection](#data-protection)
- [Known limitations](#known-limitations)
- [Project status](#project-status)
- [Screenshots and video](#screenshots-and-video)

## Why this project

Many small clubs keep their member list, attendance and fees on paper or in Excel. This app replaces that with something a trainer can use on a phone in a few taps, and gives members and parents their own view of what is paid and what is about to expire.

It started as a single phone app with a local SQLite database. It is now a client and a server, so that several people work on the same data and each of them sees only what they are allowed to.

## Features

- **Members:** personal data with OIB checksum validation, joining, leaving and returning, search, and removal of personal data of former members.
- **Groups and attendance:** sports, training groups, assigned trainers, training sessions and attendance per session with history.
- **Fees:** price list that depends on the number of sports, membership periods, cash payments, overview of who is late, revenue on the dashboard.
- **Documents:** consents of adults and guardians and medical exams, with encrypted scans and expiry dates.
- **Competitions:** published competitions with registration deadlines, Smoothcomp links, entries and results.
- **Accounts:** invitations, roles, temporary passwords that have to be changed, deactivation and an audit log.
- **Notices:** reminders in the app before a membership or a medical exam runs out.

## Who can do what

| | Admin | Trainer | Member / guardian |
|---|---|---|---|
| Members | all of the club; adds, edits, ends, removes personal data | only in their own groups, without the OIB | themself, or their children until they turn 18 |
| Groups and trainings | creates groups, assigns trainers | schedules trainings in their own groups | sees which groups they are in |
| Attendance | all groups | their own groups | their own history |
| Fees | price list, periods, cash payments, revenue | whether a membership is paid, without amounts | their own, with the amount due |
| Medical exams and consents | records them and opens the scans | records them, sees only the dates | opens their own scans |
| Competitions | publishes, enters members, records results | the same, for their own members | published competitions, own results |
| Accounts | invites, approves, resets, deactivates | asks for an invitation, an admin approves it | their own password |
| Audit log | yes | no | no |

Members and trainers get notices in the app before a membership or a medical exam runs out.

## Architecture

```mermaid
flowchart LR
    App["MAUI app<br/>(Android)"] -- "HTTPS, JWT" --> Proxy["Caddy / Cloudflare Tunnel /<br/>Tailscale Funnel"]
    Proxy --> API["ASP.NET Core Web API<br/>sign-in, permissions, rules"]
    API --> PG[("PostgreSQL")]
    API --> Files[("Scans<br/>encrypted files")]
    Worker["Reminder worker<br/>(inside the API)"] --> PG
    Backup["Nightly encrypted backup"] --> PG
    Backup --> Files
```

| Project | What is in it |
|---|---|
| `UfcX.Core` | Rules without any framework: prices, periods, permissions, passwords, encryption of scans |
| `UfcX.Api` | Minimal API endpoints, EF Core model and migrations, reminders, server commands |
| `UfcX.Client` | The typed API client and all texts of the app; no UI, so it is covered by unit tests |
| `Ultimate Fight Club X` | The MAUI app: pages and view models (MVVM with CommunityToolkit) |
| `UfcX.Tests` | Unit tests for Core and Client |
| `UfcX.Api.Tests` | Integration tests: the real API against a real PostgreSQL in Docker |

More: [data model, rules and flows](docs/database/data-model.md) · [why it is built this way](docs/Arhitecture/decisions.md)

The database enforces the important rules itself: memberships of one member never overlap, a payment equals the amount due, a scan belongs to the right member, a reminder is sent once. 152 SQL checks try to break those rules in CI.

## Database (ER diagram)

PostgreSQL, created by EF Core migrations: 27 tables and one view. Almost every table carries `club_id`, which is part of composite foreign keys, so a row of one club can never point to a row of another. To keep the diagrams readable, the links to `clubs` and the "who did it" links to `app_users` appear only as columns. The same design as SQL is in [`schema.sql`](docs/database/schema.sql).

### Accounts and members

```mermaid
erDiagram
    clubs ||--o| club_settings : "club_id"
    app_users ||--o{ refresh_tokens : "user_id"
    clubs ||--o{ club_user_roles : "club_id"
    app_users ||--o{ club_user_roles : "user_id"
    clubs ||--o{ members : "club_id"
    members ||--o{ member_user_links : "member_id"
    club_user_roles ||--o{ member_user_links : "user_id"
    members ||--o{ invitations : "member_id"
    app_users ||--o{ audit_log : "user_id"
    clubs {
        bigint id PK
        varchar name
        timestamptz created_at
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
        timestamptz email_confirmed_at
        timestamptz last_login_at
        timestamptz created_at
        integer token_version
        boolean must_change_password
    }
    refresh_tokens {
        bigint id PK
        bigint user_id FK
        bigint club_id FK
        uuid family_id
        char token_hash UK
        timestamptz created_at
        timestamptz expires_at
        timestamptz used_at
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
        timestamptz created_at
    }
    member_user_links {
        bigint club_id FK
        bigint member_id PK, FK
        bigint user_id PK, FK
        varchar access_as FK
        timestamptz created_at
    }
    invitations {
        bigint id PK
        bigint club_id FK
        varchar email
        varchar role
        bigint member_id FK
        char token_hash UK
        bigint invited_by_user_id FK
        timestamptz created_at
        timestamptz expires_at
        timestamptz accepted_at
        bigint accepted_user_id FK
        timestamptz approved_at
        bigint approved_by_user_id FK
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
        jsonb details
    }
```

### Training, fees and payments

```mermaid
erDiagram
    sports ||--o{ training_groups : "sport_id"
    training_groups ||--o{ group_trainers : "group_id"
    training_groups ||--o{ group_memberships : "group_id"
    members ||--o{ group_memberships : "member_id"
    training_groups ||--o{ training_sessions : "group_id"
    training_sessions ||--o{ attendance : "session_id"
    members ||--o{ attendance : "member_id"
    members ||--o{ membership_periods : "member_id"
    fee_plans ||--o{ membership_periods : "plan_id"
    membership_periods ||--o{ payments : "membership_period_id"
    payments ||--o{ payment_provider_events : "payment_id"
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
    group_trainers {
        bigint club_id FK
        bigint group_id PK, FK
        bigint user_id PK, FK
        varchar role FK
    }
    group_memberships {
        bigint id PK
        bigint club_id FK
        bigint group_id FK
        bigint member_id FK
        date joined_on
        date left_on
    }
    training_sessions {
        bigint id PK
        bigint club_id FK
        bigint group_id FK
        bigint trainer_user_id FK
        timestamptz starts_at
        timestamptz ends_at
    }
    attendance {
        bigint id PK
        bigint club_id FK
        bigint session_id FK
        bigint member_id FK
        varchar status
        bigint recorded_by_user_id FK
        timestamptz recorded_at
    }
    fee_plans {
        bigint id PK
        bigint club_id FK
        varchar name
        smallint min_sports
        smallint max_sports
        numeric amount
        char currency
        smallint period_months
        date valid_from
        date valid_until
    }
    membership_periods {
        bigint id PK
        bigint club_id FK
        bigint member_id FK
        bigint plan_id FK
        smallint sports_count
        date valid_from
        date valid_until
        numeric amount_due
        char currency
        varchar status
        timestamptz created_at
    }
    payments {
        bigint id PK
        bigint club_id FK
        bigint membership_period_id FK
        numeric amount FK
        char currency FK
        varchar method
        varchar provider
        varchar provider_payment_id
        varchar status
        timestamptz paid_at
        bigint payer_user_id FK
        bigint recorded_by_user_id FK
        varchar failure_reason
        timestamptz created_at
    }
    payment_provider_events {
        bigint id PK
        varchar provider
        varchar event_id
        varchar event_type
        bigint payment_id FK
        jsonb payload
        timestamptz received_at
        timestamptz processed_at
        text processing_error
    }
```

### Documents, competitions and notifications

```mermaid
erDiagram
    members ||--o{ documents : "member_id"
    members ||--o{ member_consents : "member_id"
    documents ||--o{ member_consents : "member_id"
    members ||--o{ medical_exams : "member_id"
    documents ||--o{ medical_exams : "member_id"
    competitions ||--o{ competition_entries : "competition_id"
    members ||--o{ competition_entries : "member_id"
    members ||--o{ notifications : "member_id"
    notifications ||--o{ notification_deliveries : "notification_id"
    documents {
        bigint id PK
        bigint club_id FK
        bigint member_id FK
        varchar kind
        text storage_key UK
        varchar original_filename
        varchar content_type
        integer size_bytes
        char sha256
        bigint uploaded_by_user_id FK
        timestamptz uploaded_at
        timestamptz deleted_at
    }
    member_consents {
        bigint id PK
        bigint club_id FK
        bigint member_id FK
        varchar kind
        date signed_on
        varchar signed_by_name
        date revoked_on
        bigint document_id FK
        varchar document_kind FK
        bigint recorded_by_user_id FK
        timestamptz created_at
    }
    medical_exams {
        bigint id PK
        bigint club_id FK
        bigint member_id FK
        date performed_on
        date valid_until
        bigint document_id FK
        varchar document_kind FK
        bigint recorded_by_user_id FK
        timestamptz created_at
    }
    competitions {
        bigint id PK
        bigint club_id FK
        bigint sport_id FK
        varchar name
        varchar location
        date starts_on
        date ends_on
        date registration_deadline
        text description
        varchar external_url
        boolean is_published
        bigint created_by_user_id FK
        timestamptz created_at
    }
    competition_entries {
        bigint id PK
        bigint club_id FK
        bigint competition_id FK
        bigint member_id FK
        varchar status
        varchar category
        smallint placement
        varchar result_note
        timestamptz created_at
    }
    notifications {
        bigint id PK
        bigint club_id FK
        bigint recipient_user_id FK
        bigint member_id FK
        varchar type
        varchar title
        text body
        date related_date
        varchar dedupe_key
        timestamptz created_at
        timestamptz read_at
    }
    notification_deliveries {
        bigint id PK
        bigint notification_id FK
        varchar channel
        varchar status
        smallint attempts
        varchar last_error
        timestamptz sent_at
        timestamptz created_at
    }
    push_devices {
        bigint id PK
        bigint user_id FK
        varchar platform
        text token UK
        boolean is_active
        timestamptz created_at
        timestamptz last_seen_at
    }
```

## Class diagram

UML class diagram of the entities in `UfcX.Api/Domain`. Only key attributes are shown.

```mermaid
classDiagram
    direction LR
    class Club {
        +long Id
        +string Name
    }
    class ClubSettings {
        +string Timezone
        +string Currency
        +short MedicalValidityMonths
        +short[] MembershipReminderDays
        +short[] MedicalReminderDays
    }
    class Member {
        +long Id
        +string FullName
        +string? Oib
        +DateOnly? DateOfBirth
        +DateOnly JoinedOn
        +DateOnly? LeftOn
        +string? MembershipCategory
        +DateTimeOffset? AnonymizedAt
    }
    class AppUser {
        +long Id
        +string Email
        +string PasswordHash
        +string DisplayName
        +bool IsActive
        +bool MustChangePassword
        +int TokenVersion
    }
    class RefreshToken {
        +Guid FamilyId
        +string TokenHash
        +DateTimeOffset ExpiresAt
        +DateTimeOffset? UsedAt
    }
    class ClubUserRole {
        +string Role
    }
    class MemberUserLink {
        +string AccessAs
    }
    class Invitation {
        +string Email
        +string Role
        +string TokenHash
        +DateTimeOffset ExpiresAt
        +DateTimeOffset? ApprovedAt
        +DateTimeOffset? AcceptedAt
    }
    class AuditLogEntry {
        +string Action
        +string EntityType
        +long? EntityId
        +DateTimeOffset OccurredAt
    }
    class Sport {
        +string Name
        +bool IsActive
    }
    class TrainingGroup {
        +string Name
        +bool IsActive
    }
    class GroupTrainer {
        +string Role
    }
    class GroupMembership {
        +DateOnly JoinedOn
        +DateOnly? LeftOn
    }
    class TrainingSession {
        +DateTimeOffset StartsAt
        +DateTimeOffset EndsAt
    }
    class Attendance {
        +string Status
        +DateTimeOffset RecordedAt
    }
    class FeePlan {
        +string Name
        +short MinSports
        +short? MaxSports
        +decimal Amount
        +short PeriodMonths
    }
    class MembershipPeriod {
        +DateOnly ValidFrom
        +DateOnly ValidUntil
        +decimal AmountDue
        +short SportsCount
        +string Status
    }
    class Payment {
        +decimal Amount
        +string Method
        +string Status
        +DateTimeOffset? PaidAt
    }
    class PaymentProviderEvent {
        +string EventId
        +string EventType
        +DateTimeOffset? ProcessedAt
    }
    class Document {
        +string Kind
        +string StorageKey
        +string ContentType
        +int SizeBytes
        +DateTimeOffset? DeletedAt
    }
    class MemberConsent {
        +string Kind
        +DateOnly SignedOn
        +string? SignedByName
        +DateOnly? RevokedOn
    }
    class MedicalExam {
        +DateOnly PerformedOn
        +DateOnly ValidUntil
    }
    class Competition {
        +string Name
        +DateOnly StartsOn
        +DateOnly? EndsOn
        +string? ExternalUrl
        +bool IsPublished
    }
    class CompetitionEntry {
        +string Status
        +string? Category
        +short? Placement
    }
    class Notification {
        +string Type
        +string Title
        +string DedupeKey
        +DateTimeOffset? ReadAt
    }
    class NotificationDelivery {
        +string Channel
        +string Status
        +short Attempts
    }
    class PushDevice {
        +string Platform
        +string Token
        +bool IsActive
    }
    Club "1" *-- "0..1" ClubSettings
    Club "1" -- "*" Sport
    Club "1" -- "*" Member
    Club "1" -- "*" FeePlan
    Club "1" -- "*" Competition
    Club "1" -- "*" ClubUserRole
    AppUser "1" *-- "*" RefreshToken
    AppUser "1" -- "*" ClubUserRole
    AppUser "1" -- "*" MemberUserLink
    Member "1" -- "*" MemberUserLink
    AppUser "1" -- "*" Invitation : invited by
    Member "0..1" -- "*" Invitation
    AppUser "0..1" -- "*" AuditLogEntry
    Sport "1" -- "*" TrainingGroup
    TrainingGroup "1" -- "*" GroupTrainer
    AppUser "1" -- "*" GroupTrainer
    TrainingGroup "1" -- "*" GroupMembership
    Member "1" -- "*" GroupMembership
    TrainingGroup "1" -- "*" TrainingSession
    TrainingSession "1" -- "*" Attendance
    Member "1" -- "*" Attendance
    FeePlan "1" -- "*" MembershipPeriod
    Member "1" -- "*" MembershipPeriod
    MembershipPeriod "1" -- "*" Payment
    Payment "0..1" -- "*" PaymentProviderEvent
    Member "1" -- "*" Document
    Member "1" -- "*" MemberConsent
    Member "1" -- "*" MedicalExam
    Document "0..1" -- "*" MemberConsent : scan
    Document "0..1" -- "*" MedicalExam : scan
    Sport "0..1" -- "*" Competition
    Competition "1" *-- "*" CompetitionEntry
    Member "1" -- "*" CompetitionEntry
    AppUser "1" -- "*" Notification : recipient
    Member "0..1" -- "*" Notification
    Notification "1" *-- "*" NotificationDelivery
    AppUser "1" *-- "*" PushDevice
```

## Sequence diagrams

### Signing in and staying signed in

```mermaid
sequenceDiagram
    actor U as User
    participant A as MAUI app
    participant S as API
    participant D as PostgreSQL
    U->>A: e-mail and password
    A->>S: POST /api/auth/login
    S->>S: too many wrong tries? then 429
    S->>D: find account and roles
    alt wrong password or inactive account
        S-->>A: 401, the same answer for an unknown e-mail
    else correct
        S->>D: save hash of a new refresh token
        S-->>A: access token (30 min) and refresh token
    end
    Note over A,S: Later, the access token has expired
    A->>S: POST /api/auth/refresh
    S->>D: check the token (unused, not expired)
    alt a used token comes back after more than a minute
        S->>D: delete the whole sign-in
        S-->>A: 401, sign in again
    else valid
        S->>D: mark it used, save the hash of the next one
        S-->>A: new pair of tokens
    end
```

### Invitation asked for by a trainer

```mermaid
sequenceDiagram
    actor T as Trainer
    actor Ad as Admin
    actor P as Parent
    participant S as API
    participant D as PostgreSQL
    T->>S: POST /api/invitations
    S->>D: may this trainer see the member?
    S->>D: save request, not approved
    S-->>T: waiting for approval, no code
    Ad->>S: GET /api/invitations
    S-->>Ad: waiting requests with e-mail addresses
    Ad->>S: POST /api/invitations/{id}/approve
    S->>D: save hash of a new code, mark approved
    S-->>Ad: code, shown once
    Ad-->>P: sends the code outside the app
    P->>S: POST /api/auth/accept-invitation
    S->>D: check code, create or extend the account
    S->>D: add role and link to the child
    S-->>P: the account can sign in
```

### Uploading and opening a medical scan

```mermaid
sequenceDiagram
    actor T as Trainer or admin
    actor Ad as Admin
    participant S as API
    participant F as Scan files
    participant D as PostgreSQL
    T->>S: POST /api/members/{id}/medical-exams
    S->>D: may this person see the member?
    S->>S: check date, size and content of the file
    S->>F: encrypt (AES-256-GCM) and save
    S->>D: document, exam and audit entry in one transaction
    Note over S,F: Always encrypted in production, in Development only when a key is set.<br/>If the database refuses, the file is removed
    S-->>T: saved
    Ad->>S: GET /api/documents/{id}/file
    S->>D: admin, or linked member or guardian?
    alt not allowed
        S-->>Ad: 404
    else allowed
        S->>F: read and decrypt
        S->>D: audit entry
        S-->>Ad: the scan
    end
```

## Security

- **The server decides.** Every endpoint checks the club, the role and the trainer's groups. What a person may not see answers `404`, the same as something that does not exist.
- **Sign-in.** Hashed passwords, common ones refused, five wrong tries make that address wait. Access tokens last 30 minutes, refresh tokens work once and only their hash is stored. A new password or a changed role ends old sessions at once.
- **Access ends by itself:** for a guardian on the child's 18th birthday, for everybody when the member leaves.
- **Invitations.** A trainer can only ask for one; an admin checks the address and gets the code. Otherwise a trainer could invite their own second address as a "guardian" and open medical scans.
- **Scans** are checked by content, encrypted with AES-256-GCM before they reach the disk, and every opening is in the audit log.

## Technical decisions

| Decision | Why |
|---|---|
| **MVVM** with `CommunityToolkit.Mvvm` | Pages stay free of logic and source generators remove boilerplate |
| **Typed client in its own project** (`UfcX.Client`) | Calls and texts can be unit tested without a phone |
| **ASP.NET Core, EF Core, PostgreSQL** | Mainstream stack, migrations for schema changes, strong constraints |
| **Authorization on the server** | Hiding a button protects nothing |
| **Rules in database constraints too** | They still hold when the application code has a bug |
| **Short access token and one-time refresh token** | People stay signed in, and access can still be ended at once |
| **One server with Docker Compose** | Enough for one club, and it can run for free |

The full records are in [`decisions.md`](docs/Arhitecture/decisions.md).

## Run it locally

You need the .NET 10 SDK, Docker, and Visual Studio 2026 with the .NET MAUI workload. The commands are for PowerShell, from the folder of the repository.

    git clone https://github.com/JosipGresl/Ultimate-Fight-Club-X.git
    cd Ultimate-Fight-Club-X
    docker run --name ufcx-db -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=ufcx_dev -p 5432:5432 -d postgres:16

    cd UfcX.Api
    dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=ufcx_dev;Username=postgres;Password=dev"
    dotnet user-secrets set "Jwt:SigningKey" "<at least 32 random characters>"
    dotnet user-secrets set "DevSeed:Enabled" "true"

Then choose **one** of the two sets of fictional data. The accounts differ, and the second set can only be loaded into an empty database. Every account has the password `Demo-lozinka-1`.

### A. Small demo club (quickest)

    dotnet run --launch-profile http

| Role | E-mail |
|---|---|
| Admin | `admin@example.test` |
| Trainer | `trener@example.test` |
| Member | `clan@example.test` |

### B. Full demo data (groups, fees, documents, competitions)

Load the data **before** the first start of the API:

    dotnet run --launch-profile http -- migrate
    docker cp ../docs/database/demo-data.sql ufcx-db:/tmp/demo-data.sql
    docker exec ufcx-db psql -U postgres -d ufcx_dev -v ON_ERROR_STOP=1 -f /tmp/demo-data.sql
    dotnet run --launch-profile http

| Role | E-mail |
|---|---|
| Admin | `admin@example.test` |
| Trainer | `trainer1@example.test` |
| Second trainer | `trainer2@example.test` |
| Member | `marko@example.test` |
| Guardian | `petra@example.test` |

The demo accounts exist only in Development; the server refuses to start with the seed anywhere else.

### The app

Start it from Visual Studio and enter the server address on the sign-in screen: `http://localhost:5009` on Windows, `http://10.0.2.2:5009` in the Android emulator. For a phone on the same Wi-Fi run `dotnet run --launch-profile http --urls http://0.0.0.0:5009` and use the address of the computer. Plain `http` works only in Debug builds.

## Tests

    dotnet test UfcX.Tests/UfcX.Tests.csproj
    dotnet test UfcX.Api.Tests/UfcX.Api.Tests.csproj      # Docker has to be running

GitHub Actions runs both on every pull request, applies the migrations to an empty database, runs the integrity checks, and starts the whole server from the deployment files, including a backup and a restore.

## Put it on a server

Docker Compose starts everything, with HTTPS and nightly encrypted backups, on a cloud VM or on an old laptop at home: **[docs/deployment.md](docs/deployment.md)**.

## Data protection

This is a technical description, not legal advice. The project has **not** been legally audited. The club is the data controller and has to decide, with someone who knows data protection law:

- the legal basis for keeping medical exams (health data) and for how long;
- the privacy notice that members and parents get;
- how long payment records must be kept;
- who the admins are, because they can open every scan.

What the app gives them for it: only the data a membership needs, an audit log of who opened or changed what, a consent that can be withdrawn, and *Obriši osobne podatke*, which removes a former member's name, OIB, date of birth, scans and accounts and leaves the payments without a name. A backup made earlier still holds the data until it is deleted (14 days by default).

## Known limitations

- Notices are shown in the app and can be sent by e-mail (off until a mail server is set, see `docs/deployment.md`). Push notifications work once the keys are set up; on iOS they have not been tried on a device.
- No card payments: the code has a provider interface and a signed webhook, but no provider is connected.
- No two-factor sign-in.
- One server, no high availability.
- Android only. An iOS build needs a Mac; a web client for iPhone users is an idea, not a plan.
- The fee tracker is an internal record, not a replacement for invoices or bookkeeping.

## Project status

- [x] Web API with PostgreSQL, sign-in, roles and server-side authorization
- [x] MAUI app for staff, members and guardians
- [x] Encrypted scans, audit log, removal of personal data
- [x] Unit and integration tests, CI, Docker deployment with encrypted backups
- [ ] A running server for the club
- [ ] Legal review of data protection
- [x] E-mail notices and invitation codes
- [x] Push notices for Android and iOS (not yet tried on a device)
- [ ] Card payments with a real provider
- [ ] Two-factor sign-in
- [ ] Web client for iPhone users

## Screenshots and video

The app on Windows with fictional demo data.

**[▶ Watch the demo video (about 2 min)](docs/video/windows-demo.mp4)**

### Admin

|  |  |
|---|---|
| **Members**<br>![Members](docs/screenshots/windows/02-admin-clanovi.png) | **Overview**<br>![Overview](docs/screenshots/windows/17-admin-pregled.png) |
| **Attendance**<br>![Attendance](docs/screenshots/windows/10-admin-dolasci.png) | **Fees**<br>![Fees](docs/screenshots/windows/14-admin-clanarine.png) |
| **Documents**<br>![Documents](docs/screenshots/windows/05-admin-dokumenti.png) | **More**<br>![More](docs/screenshots/windows/19-admin-vise.png) |

### Trainer

|  |  |
|---|---|
| **Only their own members**<br>![Only their own members](docs/screenshots/windows/29-trener-clanovi.png) | **Overview without money**<br>![Overview without money](docs/screenshots/windows/32-trener-pregled.png) |

### Guardian

|  |  |
|---|---|
| **The child at a glance**<br>![The child at a glance](docs/screenshots/windows/34-roditelj-profil.png) | **Notices**<br>![Notices](docs/screenshots/windows/35-roditelj-obavijesti.png) |

<details>
<summary>All screens</summary>

- [prijava](docs/screenshots/windows/01-prijava.png)
- [admin clanovi](docs/screenshots/windows/02-admin-clanovi.png)
- [admin detalji clana](docs/screenshots/windows/03-admin-detalji-clana.png)
- [admin detalji clana akcije](docs/screenshots/windows/04-admin-detalji-clana-akcije.png)
- [admin dokumenti](docs/screenshots/windows/05-admin-dokumenti.png)
- [admin dokumenti popis](docs/screenshots/windows/06-admin-dokumenti-popis.png)
- [admin dolasci clana](docs/screenshots/windows/07-admin-dolasci-clana.png)
- [admin uredi clana](docs/screenshots/windows/08-admin-uredi-clana.png)
- [admin novi clan](docs/screenshots/windows/09-admin-novi-clan.png)
- [admin dolasci](docs/screenshots/windows/10-admin-dolasci.png)
- [admin novi trening](docs/screenshots/windows/11-admin-novi-trening.png)
- [admin grupe](docs/screenshots/windows/12-admin-grupe.png)
- [admin grupa](docs/screenshots/windows/13-admin-grupa.png)
- [admin clanarine](docs/screenshots/windows/14-admin-clanarine.png)
- [admin clanarina clana](docs/screenshots/windows/15-admin-clanarina-clana.png)
- [admin cjenik](docs/screenshots/windows/16-admin-cjenik.png)
- [admin pregled](docs/screenshots/windows/17-admin-pregled.png)
- [admin pregled grupe](docs/screenshots/windows/18-admin-pregled-grupe.png)
- [admin vise](docs/screenshots/windows/19-admin-vise.png)
- [admin natjecanja](docs/screenshots/windows/20-admin-natjecanja.png)
- [admin obavijesti](docs/screenshots/windows/21-admin-obavijesti.png)
- [admin pozivnice](docs/screenshots/windows/22-admin-pozivnice.png)
- [admin postavke kluba](docs/screenshots/windows/23-admin-postavke-kluba.png)
- [admin racuni](docs/screenshots/windows/24-admin-racuni.png)
- [admin dnevnik](docs/screenshots/windows/25-admin-dnevnik.png)
- [admin promjena lozinke](docs/screenshots/windows/26-admin-promjena-lozinke.png)
- [odjava potvrda](docs/screenshots/windows/27-odjava-potvrda.png)
- [prijava pozivnicom](docs/screenshots/windows/28-prijava-pozivnicom.png)
- [trener clanovi](docs/screenshots/windows/29-trener-clanovi.png)
- [trener dolasci](docs/screenshots/windows/30-trener-dolasci.png)
- [trener clanarine](docs/screenshots/windows/31-trener-clanarine.png)
- [trener pregled](docs/screenshots/windows/32-trener-pregled.png)
- [trener vise](docs/screenshots/windows/33-trener-vise.png)
- [roditelj profil](docs/screenshots/windows/34-roditelj-profil.png)
- [roditelj obavijesti](docs/screenshots/windows/35-roditelj-obavijesti.png)
- [roditelj natjecanja](docs/screenshots/windows/36-roditelj-natjecanja.png)

</details>

The first version (one phone, SQLite, no accounts) is published as a [pre-release](../../releases) with an APK.

## How the project is developed

Every change has its own branch and is merged through a pull request with a merge commit, after CI passes.

## Author

**Josip Gresl** · [GitHub](https://github.com/JosipGresl)

## License

No license has been chosen yet, so by default all rights are reserved. The club's name and logo belong to the club.
