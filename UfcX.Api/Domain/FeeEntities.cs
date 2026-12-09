namespace UfcX.Api.Domain;

public static class PeriodStatus
{
    public const string Pending = "pending";
    public const string Paid = "paid";
    public const string Cancelled = "cancelled";
}

public static class PaymentStatus
{
    public const string Pending = "pending";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";
    public const string Refunded = "refunded";
}

public static class PaymentMethod
{
    public const string Card = "card";
    public const string Cash = "cash";
    public const string BankTransfer = "bank_transfer";
}

public class FeePlan
{
    public long Id { get; set; }
    public long ClubId { get; set; }
    public string Name { get; set; } = "";
    public short MinSports { get; set; }
    public short? MaxSports { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "EUR";
    public short PeriodMonths { get; set; } = 1;
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidUntil { get; set; }
}

public class MembershipPeriod
{
    public long Id { get; set; }
    public long ClubId { get; set; }
    public long MemberId { get; set; }
    public long PlanId { get; set; }
    public short SportsCount { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly ValidUntil { get; set; }
    public decimal AmountDue { get; set; }
    public string Currency { get; set; } = "EUR";
    public string Status { get; set; } = PeriodStatus.Pending;
    public DateTimeOffset CreatedAt { get; set; }

    public Member Member { get; set; } = null!;
    public FeePlan Plan { get; set; } = null!;
}

public class Payment
{
    public long Id { get; set; }
    public long ClubId { get; set; }
    public long MembershipPeriodId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "EUR";
    public string Method { get; set; } = "";
    public string? Provider { get; set; }
    public string? ProviderPaymentId { get; set; }
    public string Status { get; set; } = PaymentStatus.Pending;
    public DateTimeOffset? PaidAt { get; set; }
    public long? PayerUserId { get; set; }
    public long? RecordedByUserId { get; set; }
    public string? FailureReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class PaymentProviderEvent
{
    public long Id { get; set; }
    public string Provider { get; set; } = "";
    public string EventId { get; set; } = "";
    public string EventType { get; set; } = "";
    public long? PaymentId { get; set; }
    public string Payload { get; set; } = "{}";
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public string? ProcessingError { get; set; }
}