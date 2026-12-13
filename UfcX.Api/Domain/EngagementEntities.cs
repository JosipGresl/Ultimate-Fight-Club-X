using System.Net;

namespace UfcX.Api.Domain;

public static class EntryStatus
{
    public const string Registered = "registered";
    public const string Withdrawn = "withdrawn";
    public const string Competed = "competed";
}

public static class NotificationTypes
{
    public const string MembershipExpiring = "membership_expiring";
    public const string MembershipExpired = "membership_expired";
    public const string MedicalExpiring = "medical_expiring";
    public const string MedicalExpired = "medical_expired";
    public const string ConsentMissing = "consent_missing";
    public const string PaymentSucceeded = "payment_succeeded";
    public const string PaymentFailed = "payment_failed";
    public const string CompetitionPublished = "competition_published";
    public const string Custom = "custom";
}

public static class DeliveryChannels
{
    public const string Push = "push";
    public const string Email = "email";
}

public static class DeliveryStatus
{
    public const string Pending = "pending";
    public const string Sent = "sent";
    public const string Failed = "failed";
    public const string Skipped = "skipped";
}

public static class PushPlatforms
{
    public const string Android = "android";
    public const string Ios = "ios";
    public const string Web = "web";
}

// The key names the thing that expires (the period or the exam), not the member, so next
// year's exam gets new keys and its reminders are not suppressed by this year's.
public static class NotificationKeys
{
    public static string MembershipExpiring(long periodId, int daysBefore) => $"membership_expiring:period-{periodId}:{daysBefore}";
    public static string MembershipExpired(long periodId) => $"membership_expired:period-{periodId}";
    public static string MedicalExpiring(long examId, int daysBefore) => $"medical_expiring:exam-{examId}:{daysBefore}";
    public static string MedicalExpired(long examId) => $"medical_expired:exam-{examId}";
}

public class Competition
{
    public long Id { get; set; }
    public long ClubId { get; set; }
    public long? SportId { get; set; }
    public string Name { get; set; } = "";
    public string? Location { get; set; }
    public DateOnly StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }
    public DateOnly? RegistrationDeadline { get; set; }
    public string? Description { get; set; }
    // Link to the event page (Smoothcomp); signing up happens there.
    public string? ExternalUrl { get; set; }
    public bool IsPublished { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class CompetitionEntry
{
    public long Id { get; set; }
    public long ClubId { get; set; }
    public long CompetitionId { get; set; }
    public long MemberId { get; set; }
    public string Status { get; set; } = EntryStatus.Registered;
    public string? Category { get; set; }
    public short? Placement { get; set; }
    public string? ResultNote { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public Competition Competition { get; set; } = null!;
    public Member Member { get; set; } = null!;
}

public class Notification
{
    public long Id { get; set; }
    public long ClubId { get; set; }
    public long RecipientUserId { get; set; }
    public long? MemberId { get; set; }
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateOnly? RelatedDate { get; set; }
    public string DedupeKey { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }

    public List<NotificationDelivery> Deliveries { get; set; } = new();
}

public class NotificationDelivery
{
    public long Id { get; set; }
    public long NotificationId { get; set; }
    public string Channel { get; set; } = "";
    public string Status { get; set; } = DeliveryStatus.Pending;
    public short Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public Notification Notification { get; set; } = null!;
}

public class PushDevice
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Platform { get; set; } = "";
    public string Token { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
}

public class AuditLogEntry
{
    public long Id { get; set; }
    public long? ClubId { get; set; }
    public long? UserId { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public long? EntityId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public IPAddress? IpAddress { get; set; }
    public string? Details { get; set; }   // JSON; keep personal data out of it
}