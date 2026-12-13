# Ultimate Fight Club X

A mobile app for managing a combat sports club: members, attendance, membership fees and a statistics dashboard. Built with **.NET MAUI** as an independent student project for the club I train at.

![CI](https://github.com/JosipGresl/Ultimate-Fight-Club-X/actions/workflows/ci.yml/badge.svg)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![.NET MAUI](https://img.shields.io/badge/.NET%20MAUI-Android%20%7C%20Windows-1E3A5F)
![Status](https://img.shields.io/badge/status-pre--release-orange)

> **Status: pre-release.** The app works, but it is still in development and is **not ready for real-world use** yet (see [Known limitations](#known-limitations)). All data shown in this repository and in the screenshots is fictional.

## Contents

- [Why this project](#why-this-project)
- [Screenshots](#screenshots)
- [Video](#video)
- [Features](#features)
- [Architecture](#architecture)
- [Technical decisions](#technical-decisions)
- [Getting started](#getting-started)
- [Data and privacy](#data-and-privacy)
- [Known limitations](#known-limitations)
- [Development plan](#development-plan)
- [How the project is developed](#how-the-project-is-developed)
- [Author](#author)


## Why this project

Many small clubs still keep their member list, attendance and fees on paper or in Excel. This app is an attempt to replace that with something a trainer can use on a phone in a few taps: mark who came to training, see who has not paid, and spot members who stopped showing up.

## Screenshots

<!-- Add your screenshots to docs/screenshots/ and keep the file names below, or change the paths. -->

| Dashboard | Members | Attendance |
|---|---|---|
| ![Dashboard](docs/screenshots/dashboard.png) | ![Members](docs/screenshots/members.png) | ![Attendance](docs/screenshots/attendance.png) |

| Fees | Member details | Add member |
|---|---|---|
| ![Fees](docs/screenshots/fees.png) | ![Member details](docs/screenshots/member-details.png) | ![Add member](docs/screenshots/add-member.png) |

## Video
Video of the app in action, recorded on an Android phone. The app is still in development, so some features are not implemented yet. The video:

![Video](docs/video/video_of_app_testing.mp4)

## Features

**Members**
- Member profiles with the fields a membership list needs under the Croatian Associations Act (name, OIB, date of birth, join date, membership category, leave date)
- Validation: OIB checksum, duplicate OIB detection, join date cannot precede birth date
- Minors require a legal guardian and a recorded consent
- Search by name or group, filter out former members, end or reactivate a membership
- Permanent deletion with confirmation (removes the member together with their attendance and payments)
- OIB is masked on the details screen

**Attendance**
- Pick a group and a date, toggle who attended, save
- Per-member attendance statistics on the details screen

**Membership fees**
- Record payments with amount, date and number of months paid
- Paying in advance extends the current validity instead of overlapping it
- Status per member: paid, due soon (within 7 days), overdue, no payment recorded
- Overview sorted so that problems appear first, with a filter for overdue members

**Dashboard**
- Active members, new members this month, overdue fees, revenue this month
- Revenue for the last 6 months
- Average attendance per group over the last 30 days
- Inactive members (no attendance for 30+ days) with a shortcut to their profile

**UI**
- Light and dark theme, styled in the club's colours (dark with a red accent)
- Shared styles for cards and buttons defined in one place

## Architecture

### Current architecture (v1: single device)

The app is a single .NET MAUI project that follows MVVM. Pages only display what their view model exposes, and view models never touch the database directly.

```mermaid
flowchart LR
    View["XAML pages<br/>(Views)"] -- "bindings, commands" --> VM["ViewModels<br/>(state and logic)"]
    VM --> DB["MemberDatabase<br/>(service)"]
    DB --> SQLite[("Local SQLite file<br/>on the device")]
```

| Layer | Location | Responsibility |
|---|---|---|
| Views | `*.xaml`, `*.xaml.cs` | Layout and navigation, no business logic |
| ViewModels | `ViewModels/` | Screen state, commands, validation, statistics |
| Services | `Services/` | All database access in one class (`MemberDatabase`) |
| Models | `Models/` | `Member`, `Attendance`, `Payment` |
| Helpers | `Helpers/` | Pure logic that is easy to test: `OibValidator`, `FeeStatus`, `ClubOptions` |

The services are registered in `MauiProgram.cs` and injected into view models and pages through the built-in dependency injection container.

```
Ultimate Fight Club X/
├── UfcX.Core/       Entities and pure logic with no UI dependencies (OibValidator, FeeStatus, DashboardCalculator)
├── UfcX.Tests/      xUnit tests for UfcX.Core
├── ViewModels/      MVVM view models for members, attendance, fees, dashboard, details
├── Services/        IMemberRepository and its SQLite implementation (MemberDatabase)
├── Platforms/       Platform-specific code (Android, Windows, ...)
├── Resources/       Styles, colours, icons, fonts
└── *.xaml / *.cs    Pages
```

### Current data model (SQLite)

```mermaid
erDiagram
    Member ||--o{ Attendance : "attends"
    Member ||--o{ Payment : "pays"

    Member {
        int Id PK
        string FullName
        string Oib
        date DateOfBirth
        date JoinDate
        date LeaveDate
        string MembershipCategory
        string Group
        string GuardianName
        bool GuardianConsent
    }
    Attendance {
        int Id PK
        int MemberId
        date Date
    }
    Payment {
        int Id PK
        int MemberId
        decimal Amount
        date PaymentDate
        date ValidUntil
    }
```

The relations are made through `MemberId` only and are not enforced by foreign keys. Deleting a member removes their attendance and payments in one transaction. A member belongs to exactly one group, stored as text, and attendance is recorded per date rather than per training session. These are the main limits the next data model removes.

### Target architecture (v2: shared data)

Today every phone has its own database, so several trainers cannot work on the same data. The planned architecture moves data and rules to a server:

```mermaid
flowchart LR
    App["MAUI app<br/>(Android, Windows)"] -- "HTTPS + token" --> API
    Web["Web client / PWA<br/>(planned, for iPhone)"] -- "HTTPS + token" --> API
    API["ASP.NET Core Web API<br/>authentication, authorization,<br/>business rules"] --> PG[("PostgreSQL")]
```

Principles:

- **Business rules live on the server**, not in the UI. Clients only present data.
- **Authorization is enforced by the API.** Hiding the delete button from a trainer does not protect anything: the API must check on its own that the signed-in user may perform the operation (role, club, and group).
- **Database constraints are a safety net**, not a replacement for authorization checks.
- The schema is created with **EF Core migrations**, not by running a SQL script by hand.

### Data model (v2)

The multi-user database is implemented as EF Core migrations for PostgreSQL: 26 tables covering members and accounts, sports and groups, attendance, fee plans, membership periods and online payments, documents, consents and medical exams, competitions, and notifications. The full diagrams, the rules and who enforces them, the payment and reminder flows and the data protection notes are in [`docs/database/data-model.md`](docs/database/data-model.md).

```mermaid
erDiagram
    clubs ||--o{ members : "has"
    clubs ||--o{ sports : "offers"
    sports ||--o{ training_groups : "contains"
    members ||--o{ group_memberships : "joins"
    training_groups ||--o{ group_memberships : "has"
    app_users ||--o{ club_user_roles : "holds"
    app_users ||--o{ member_user_links : "sees"
    members ||--o{ member_user_links : "visible to"
    members ||--o{ membership_periods : "covered by"
    fee_plans ||--o{ membership_periods : "priced by"
    membership_periods ||--o{ payments : "settled by"
    members ||--o{ documents : "has"
    members ||--o{ medical_exams : "had"
    members ||--o{ member_consents : "gave"
    members ||--o{ competition_entries : "enters"
    competitions ||--o{ competition_entries : "has"
    app_users ||--o{ notifications : "receives"
```

The database enforces the important rules itself (no overlapping memberships, a payment equals the amount due, a scan always belongs to the right member, one reminder per recipient), and a regression suite of 152 checks proves it. The suite runs in CI against a PostgreSQL service container on every Pull Request. The reasoning behind the main choices is recorded in [`docs/architecture/decisions.md`](docs/architecture/decisions.md).

**What changes compared to the current model**

| Current (v1) | Proposed (v2) | Consequence |
|---|---|---|
| `Member.Group` as a text field | `training_groups` and `group_memberships` | A member can be in several groups, with history. Existing text values have to be migrated |
| Attendance = member + date | `training_sessions` and `attendance` with a status | Attendance belongs to a real training, so a training schedule becomes part of the app |
| `Payment` with `ValidUntil` | `membership_periods` and `payments` | "What the period covers" is separated from "what was paid". `FeeStatus` has to be reworked |
| No users | `app_users` and `club_user_roles` | Login and roles are introduced |
| OIB unique across the whole database | OIB unique per club | Prepared for several clubs |
| Members and users are the same thing | Members are separate from user accounts | Not every member needs an account, and a trainer does not have to be a member |

**Open design questions** (to be decided before implementation)

- **Trainer to group assignment is missing.** The rule "a trainer only sees their own groups" cannot be enforced without a table that links trainers and groups.
- **Deleting members.** Attendance and payments reference members, so the current "delete permanently" cannot work as it does today. Options: anonymisation instead of deletion, or cascading deletes. Retention rules for payment records still have to be clarified with the club's accountant.
- **Membership periods can overlap.** Whether a member has paid is a comparison of payments with `amount_due`, which is business logic rather than a constraint.
- **OIB protection.** At the start the API only returns it to roles allowed to see it. Encryption at rest is a later step.
- **A member could be active twice in the same group.** A partial unique index on rows where `left_on` is empty would prevent this.
- **Does a member train in several groups at once?** This decides whether `group_memberships` is really needed or can be simplified.

## Technical decisions

| Decision | Why |
|---|---|
| **MVVM** with `CommunityToolkit.Mvvm` | Keeps pages free of logic, makes logic testable, and the toolkit's source generators remove boilerplate |
| **All database access in one service** | View models do not depend on SQLite, so the storage layer can be replaced by an API client without rewriting the screens |
| **Local SQLite first** | The fastest way to get a working prototype and real feedback before building a server |
| **Dependency injection** | Services and view models are created by the container, which keeps classes loosely coupled |
| **Status and OIB logic in helper classes** | Pure functions (`FeeStatus`, `OibValidator`) are the easiest part of the app to unit test |
| **PostgreSQL + ASP.NET Core + EF Core** for the next version | Mainstream stack, migrations for schema changes, constraints for data integrity |
| **Authorization on the server** | UI checks are not security |
| **Feature branches, Pull Requests, merge commits** | Readable history; squashing would rewrite hashes of chained branches |

## Getting started

### Run the database locally

    docker run --name ufcx-db -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=ufcx -p 5432:5432 -d postgres:16
    docker exec ufcx-db psql -U postgres -c "CREATE DATABASE ufcx_dev"

Make sure you are in the `UfcX.Api` folder and run the following commands to set the connection string and create the schema:

    dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=ufcx_dev;Username=postgres;Password=dev"
    dotnet ef database update 


How to load the demo data and run the integrity checks is described in `docs/database/data-model.md`.

### Try it on Android (no setup)

1. Open the [latest release](../../releases) and download the `.apk` file.
2. Copy it to an Android phone and open it. Android will ask you to allow installing from an unknown source.
3. The app starts with an empty database, so add a few made-up members to try it out.

### Build from source

Requirements:
- Visual Studio 2026 with the **.NET Multi-Platform App UI development** workload
- .NET 10 SDK

```
git clone https://github.com/JosipGresl/Ultimate-Fight-Club-X.git
```

Open the solution in Visual Studio, choose a target (**Windows Machine**, an Android emulator or a USB-connected Android phone) and press **F5**.

There is no backend to run yet. The API, the database in Docker and the test commands will be documented here when they exist.

## Running the tests

```
dotnet test UfcX.Tests/UfcX.Tests.csproj
```

The same command runs on every Pull Request through GitHub Actions.

## Data and privacy

- All data is stored **locally on the device** in a SQLite file. Nothing is sent anywhere.
- The repository contains **no real member data**. Use made-up data for demos and screenshots.
- The app handles personal data (including OIB), so the design follows data minimisation: only fields needed for a membership list are stored, and the OIB is masked in the UI.
- This project has **not** been legally audited. It is not a guarantee of GDPR compliance, and a club that wants to use it for real members should get advice first.

## Known limitations

- **Single device.** Each phone has its own database, so several trainers cannot share the same data yet.
- **No login or roles.** Anyone with the phone can see everything, including fees.
- **Not tested on iOS.** Building for iOS requires a Mac, and sharing an iOS app with others requires a paid Apple developer account. A web client is planned for iPhone users.
- **No automated tests yet.**
- The fee tracker is an internal record, not a replacement for invoices or bookkeeping.

## Development plan

**Phase 1: working prototype** (done)
- [x] Members, attendance, fees, dashboard
- [x] MVVM, SQLite, dependency injection
- [x] Light and dark theme in the club's colours
- [x] Pre-release APK for Android

**Phase 2: foundation for the backend**
- [x] Extract an `IMemberRepository` interface so view models do not depend on SQLite
- [x] xUnit tests for `OibValidator` and `FeeStatus`
- [x] Unit tests for the dashboard calculations
- [x] GitHub Actions: build and run tests on every Pull Request
- [x] Decide the open design questions above (trainer to group, deletion, overlapping periods)

**Phase 3: backend**
- [x] ASP.NET Core Web API project with EF Core and PostgreSQL
- [x] Migrations for the full data model (26 tables), with the integrity rules enforced by the database
- [x] Integrity regression suite (152 checks) run in CI against a PostgreSQL service container
- [x] Authentication (JWT, password hashing), roles per club and invitations
- [x] Endpoints for members, groups and attendance, with server-side authorisation
- [x] Fee plan selection by the number of distinct sports, with unit tests
- [x] Online card payments with a signed webhook, behind a provider interface
- [x] Document upload and download with authorisation and an audit trail
- [x] Daily reminder job that writes in-app notices for members, guardians and trainers
- [ ] Sending the notices as push and e-mail
- [x] Competitions list with Smoothcomp links and results, and a per-member overview endpoint
- [x] API integration tests (Testcontainers)

**Phase 4: authentication and authorization**
- [x] Login with hashed passwords and tokens
- [x] Roles: administrator, trainer, member and guardian
- [x] Server-side checks per club, role and trainer's groups
- [x] Hide OIB and payments from roles that must not see them

**Phase 5: clients**
- [ ] MAUI app talks to the API instead of SQLite
- [ ] Web client usable from iPhone without installing anything
- [ ] Training schedule and attendance per session

**Later**
- [ ] Export of the member list (CSV/PDF)
- [x] Fee reminders (in-app notices)
- [ ] Belt progress
- [ ] Several clubs in one installation
- [ ] Architecture decision records (ADRs) for the major choices

## How the project is developed

Every feature lives on its own branch and is merged through a Pull Request with a merge commit. Bugs are fixed on `bugfix/*` branches. Releases are published on GitHub with a downloadable APK.

## Author

**Josip Gresl** · [GitHub](https://github.com/JosipGresl)

## License

No license has been chosen yet, so by default all rights are reserved. The club's name and logo belong to the club and are not covered by any license that may be added later.