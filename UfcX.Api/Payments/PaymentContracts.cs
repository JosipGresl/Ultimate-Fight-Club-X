namespace UfcX.Api.Payments;

public record StartCheckoutRequest(string? ReturnUrl);

public record CheckoutResponse(long PaymentId, string CheckoutUrl);

public record PaymentInfo(
    long Id, long MembershipPeriodId, string Method, string Status, decimal Amount, string Currency,
    DateTimeOffset? PaidAt, string? FailureReason);

public record WebhookResponse(string Status);
