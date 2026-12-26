# Ultimate Fight Club X

An app for running a combat sports club: members, training groups, attendance, membership fees, medical exams, consents and competitions. An **Android app** in .NET MAUI talks to an **ASP.NET Core Web API** with **PostgreSQL**. I built it on my own, for the club I train at.

![CI](https://github.com/JosipGresl/Ultimate-Fight-Club-X/actions/workflows/ci.yml/badge.svg)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![.NET MAUI](https://img.shields.io/badge/.NET%20MAUI-Android-1E3A5F)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-16-336791)
![Status](https://img.shields.io/badge/status-pilot-orange)

> **Status:** ready for a trial with made-up data. Before real members are entered, the club has to settle the points under [Data protection](#data-protection). Everything shown in this repository is fictional.

## Contents

- [Who can do what](#who-can-do-what)
- [Architecture](#architecture)
- [Security](#security)
- [Run it locally](#run-it-locally)
- [Tests](#tests)
- [Put it on a server](#put-it-on-a-server)
- [Data protection](#data-protection)
- [Known limitations](#known-limitations)
- [Screenshots of the first version](#screenshots-of-the-first-version)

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

More: [class diagram](docs/class-diagram.md) · [data model, rules and flows](docs/database/data-model.md) · [why it is built this way](docs/Arhitecture/decisions.md)

The database enforces the important rules itself: memberships of one member never overlap, a payment equals the amount due, a scan belongs to the right member, a reminder is sent once. 152 SQL checks try to break those rules in CI.

## Security

- **The server decides.** Every endpoint checks the club, the role and the trainer's groups. What a person may not see answers `404`, the same as something that does not exist.
- **Sign-in.** Hashed passwords, common ones refused, five wrong tries make that address wait. Access tokens last 30 minutes, refresh tokens work once and only their hash is stored. A new password or a changed role ends old sessions at once.
- **Access ends by itself:** for a guardian on the child's 18th birthday, for everybody when the member leaves.
- **Invitations.** A trainer can only ask for one; an admin checks the address and gets the code. Otherwise a trainer could invite their own second address as a "guardian" and open medical scans.
- **Scans** are checked by content, encrypted with AES-256-GCM before they reach the disk, and every opening is in the audit log.

## Run it locally

You need the .NET 10 SDK, Docker, and Visual Studio 2026 with the .NET MAUI workload.

    docker run --name ufcx-db -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=ufcx_dev -p 5432:5432 -d postgres:16

    cd UfcX.Api
    dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=ufcx_dev;Username=postgres;Password=dev"
    dotnet user-secrets set "Jwt:SigningKey" "<at least 32 random characters>"
    dotnet user-secrets set "DevSeed:Enabled" "true"
    dotnet run --launch-profile http

The seed applies the migrations and makes a demo club (only in Development). All three accounts have the password `Demo-lozinka-1`:

| | |
|---|---|
| Admin | `admin@example.test` |
| Trainer | `trener@example.test` |
| Member | `clan@example.test` |

Then start the app from Visual Studio and enter the server address on the sign-in screen: `http://localhost:5009` on Windows, `http://10.0.2.2:5009` in the Android emulator. For a phone on the same Wi-Fi run `dotnet run --launch-profile http --urls http://0.0.0.0:5009` and use the address of the computer. Plain `http` works only in Debug builds.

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

- Notices are shown in the app; push and e-mail are not sent yet. Invitation codes are sent by hand.
- No card payments: the code has a provider interface and a signed webhook, but no provider is connected.
- No two-factor sign-in.
- One server, no high availability.
- Android only. An iOS build needs a Mac; a web client for iPhone users is an idea, not a plan.
- The fee tracker is an internal record, not a replacement for invoices or bookkeeping.

## Screenshots of the first version

The first version (one phone, SQLite, no accounts) is published as a [pre-release](../../releases) with an APK. The app looks different today; new pictures will replace these.

| Dashboard | Members | Member details |
|---|---|---|
| ![Dashboard](docs/screenshots/dashboard.png) | ![Members](docs/screenshots/members.png) | ![Member details](docs/screenshots/member-details.png) |

[Video of the first version](docs/video/video_of_app_testing.mp4)

## How the project is developed

Every change has its own branch and is merged through a pull request with a merge commit, after CI passes.

## Author

**Josip Gresl** · [GitHub](https://github.com/JosipGresl)

## License

No license has been chosen yet, so by default all rights are reserved. The club's name and logo belong to the club.
