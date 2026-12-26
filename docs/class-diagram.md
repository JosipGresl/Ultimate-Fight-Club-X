# Domain model

UML class diagram of the entities in `UfcX.Api/Domain`. Only key attributes are shown. Other `ClubId` links and "who recorded it" links to `AppUser` are left out.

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
