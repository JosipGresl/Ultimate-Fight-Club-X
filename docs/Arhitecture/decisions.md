# Architecture decisions

A short record of the technical decisions in Ultimate Fight Club X, why they were taken and what they cost. Status is **Accepted** when the decision is implemented and **Proposed** when it is agreed as the plan but not built yet.

## ADR-001: MVVM with a repository interface

**Status:** Accepted (first version)

**Context.** The first version is a single .NET MAUI app with a local SQLite database. Pages should not contain logic, and the storage must be replaceable.

**Decision.** Use MVVM with `CommunityToolkit.Mvvm`. View models depend on `IMemberRepository`, not on the SQLite class. Pure logic (`OibValidator`, `FeeStatus`, `DashboardCalculator`) lives in `UfcX.Core` and is covered by unit tests.

**Consequences.** Pages stay thin and the logic is testable without a phone. The interface was written for one club on one device, so it changes when the app moves to the API.

## ADR-002: A server with a Web API and PostgreSQL for the multi-user version

**Status:** Accepted

**Context.** Several trainers and members must work on the same data, and members must log in. A database file on each phone cannot do that, and the app cannot talk to a database directly: the credentials would be inside the app and there would be no way to say who may see what.

**Decision.** The mobile app talks to an ASP.NET Core Web API over HTTPS. The API owns the business rules and authorisation and is the only client of PostgreSQL.

**Consequences.** More moving parts to build and host. Authorisation is enforced in one place. Hiding a button in the UI is never treated as security.

## ADR-003: Sports and groups are separate, and the price depends on the number of sports

**Status:** Accepted

**Context.** A membership costs 50 EUR for one sport and 60 EUR for several, and a member can train several sports. Groups such as "MMA beginners" and "MMA advanced" are the same sport.

**Decision.** `training_groups` belong to a `sport`. A member joins groups through `group_memberships`. The plan is chosen by the number of **distinct sports** in the member's active groups.

**Consequences.** Adding a group never changes a price by accident. Moving a member between groups of one sport costs nothing.

## ADR-004: Effective-dated fee plans and a price snapshot on every period

**Status:** Accepted

**Context.** Prices change. A paid month must keep the price it was paid at.

**Decision.** `fee_plans` carry a valid-from and valid-until date, and an exclusion constraint allows only one plan per number of sports on any day. Every `membership_periods` row copies the amount and the number of sports at creation.

**Consequences.** A price change is a new plan row, never an update. History stays correct. The amount of a period cannot be edited once created.

## ADR-005: Inclusive date ranges and one-month periods

**Status:** Accepted

**Context.** The first version stored `ValidUntil` as the start plus the paid months, which is one day later than the last valid day.

**Decision.** `valid_from` and `valid_until` are both inclusive. A monthly period starting on 15 November ends on 14 December, and the next one starts on 15 December. Non-cancelled periods of one member cannot overlap (exclusion constraint).

**Consequences.** No gaps and no double coverage. Data from the first version needs a one-day shift when it is migrated.

## ADR-006: Members are separate from accounts, and guardians have accounts

**Status:** Accepted

**Context.** Not every member has an account, many members are children, and a parent may have several children in the club.

**Decision.** `members` hold the person's data. `member_user_links` connect accounts to members, either as the member themself or as a guardian. A club-level role (`admin`, `trainer`, `member`, `guardian`) lives in `club_user_roles`. Foreign keys check that an account holds the role it is linked with.

**Consequences.** One guardian account sees all of a parent's children. A trainer does not have to be a member and a member does not need an account.

## ADR-007: Credentials through ASP.NET Core Identity, roles per club in our own table

**Status:** Replaced by ADR-015 (only Identity's password hasher is used)

**Context.** Password hashing, lockout and reset tokens are easy to get wrong. Roles are per club, which Identity's global roles do not model.

**Decision.** Use ASP.NET Core Identity for credentials, with `app_users` as the Identity user table, and keep roles in `club_user_roles`. New accounts are created through invitations (`invitations` stores only a hash of the token).

**Consequences.** The Identity migration adds its own columns to `app_users`. Authorisation policies check the role in the club of the requested resource.

## ADR-008: Documents stay out of the database, and health data is minimised

**Status:** Accepted

**Context.** The trainer uploads photos of consents and medical exams. A medical exam is health data, a special category under the GDPR.

**Decision.** The database holds metadata only; files go to private object storage and are served through the API after an authorisation check. For a medical exam only the dates and the scan are stored. A composite foreign key makes a scan belong to the same member and to the right kind of document. Foreign keys to documents are `RESTRICT`, so deleting a row can never leave an orphaned file.

**Consequences.** A storage service has to be chosen and secured. Who may open a scan and the legal basis must be agreed with the club before real data is used.

## ADR-009: Integrity is enforced by the database and proven by a regression suite

**Status:** Accepted

**Context.** Application code has bugs, and a rule that lives only in the API can be skipped by the next feature.

**Decision.** Rules that can be expressed as constraints are constraints (unique and partial indexes, checks, composite foreign keys, exclusion constraints). A suite of 152 checks tries to break each rule and requires the expected SQLSTATE. It runs against a PostgreSQL service container in CI on every Pull Request.

**Consequences.** A migration that drops a rule fails the build. The suite found real defects while it was written, for example a missing default value and a foreign key that was missing on one table.

## ADR-010: Tenant isolation through composite foreign keys

**Status:** Accepted

**Context.** The model should allow several clubs even though the first version has one.

**Decision.** Every table carries `club_id` and references its parents with `(club_id, id)`, so a row of one club cannot reference a row of another. The API still checks the club of every request.

**Consequences.** Keys are wider and mappings need explicit principal keys. Adding a second club later needs no schema change.

## ADR-011: Reminders come from a daily job with an idempotent key

**Status:** Accepted (notices in the app; push and e-mail are not sent yet)

**Context.** Members, guardians and trainers must be told when a membership or a medical exam is about to expire, and nobody should get the same reminder twice.

**Decision.** A daily job creates one `notifications` row per recipient. The unique `(recipient_user_id, dedupe_key)` makes it safe to run twice. The key names the thing that expires (an exam or a period), not the member, so next year's exam is not silenced by this year's. `notification_deliveries` tracks push and e-mail so failures can be retried.

**Consequences.** The notification text is stored when it is created. Delivery needs a push provider, which for iOS means an Apple developer account.

## ADR-012: Payments through a hosted checkout, with idempotent webhooks

**Status:** Accepted (schema), Proposed (flow)

**Context.** Members must pay in the app, and card data must never reach this system.

**Decision.** The payment provider hosts the checkout. We store its reference and the webhook events (`payment_provider_events`, unique per provider and event id). A payment must equal the amount due of its period (composite foreign key) and a period has at most one pending or succeeded payment.

**Consequences.** Retries are safe. Partial payments are not supported in this version. The provider and the fiscalisation of card payments are still to be decided.

## ADR-013: Members are anonymised, not deleted

**Status:** Accepted

**Context.** A club must keep payment records and a membership list, while a member may ask for their data to be removed.

**Decision.** A member with payments or documents cannot be deleted. Anonymising removes the documents and the personal fields, sets `anonymized_at` and keeps payments and attendance without personal data. Hard deletion is only for entries made by mistake.

**Consequences.** Retention periods have to be confirmed with the club and its accountant.

## ADR-014: EF Core code-first, with SQL in the migration for rules EF cannot express

**Status:** Accepted

**Context.** Exclusion constraints, foreign keys over generated columns and a case-insensitive unique index are not expressed by the EF model.

**Decision.** Tables, columns, keys, checks and the simple indexes come from the EF mapping. The rest is added as SQL in the same migration (with an idempotent `Down`). The integrity suite is what proves the migrated database matches the design.

**Consequences.** A migration that was already applied is never edited; a new migration is added instead. Properties that are part of an alternate key cannot be changed through EF after they are saved.

## ADR-015: Own sign-in with short access tokens and rotating refresh tokens

**Status:** Accepted

**Context.** The full Identity stack brings tables and features (global roles, cookies, e-mail confirmation) that do not fit roles per club and an app without e-mail sending. A token that is valid for long cannot be taken back; a short one makes people sign in twice an hour.

**Decision.** Use only Identity's password hasher. Access tokens last 30 minutes and carry a version that is compared with the database on every call. Refresh tokens last 30 days, work once, are stored as a hash, and a second use ends the whole sign-in.

**Consequences.** One small database read per call. A new password, a deactivation or a changed role works at once. Two-factor sign-in would have to be added by hand.

## ADR-016: A trainer's invitation needs an admin's approval

**Status:** Accepted

**Context.** An account linked to a member can open that member's medical scans, which a trainer must not see. There is no e-mail sending, so nobody proves that an address is theirs. A trainer could invite their own second address as a "guardian".

**Decision.** A trainer only asks. The code is created when an admin approves, and only the admin gets it.

**Consequences.** One more step for the admin. The approval has to be done with the member or parent, not by looking at the address alone.

## ADR-017: Scans are encrypted by the application

**Status:** Accepted

**Context.** Disks are lost, sold and copied, and backups travel.

**Decision.** AES-256-GCM with one key from the configuration, bound to the storage key. The server refuses to start in production without it.

**Consequences.** Losing the key loses every scan. A new key needs a tool that encrypts the files again, which does not exist yet. The database (including the OIB) relies on the encrypted disk.

## ADR-018: One server with Docker Compose

**Status:** Accepted

**Context.** One club, a student project, no budget.

**Decision.** PostgreSQL, the API and the backup run in Docker Compose on one computer. The login throttle and the rate limits live in memory.

**Consequences.** Cheap and easy to move. When the computer is off, the app is off. A second API instance would need shared counters.

## Open decisions

- Payment provider and the fiscalisation of card payments.
- Whether minors get their own accounts.
- What a second sport costs in the middle of a month.
- Whether training is blocked or only flagged when a medical exam or a consent is missing.
- Whether honorary members pay nothing.
