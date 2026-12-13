using System.Text.Json;
using UfcX.Core.Payments;

namespace UfcX.Api.Payments;

/// <summary>What the payment page needs: our own payment id, the amount, and where to send the person afterwards.</summary>
public record CheckoutSessionRequest(long PaymentId, decimal Amount, string Currency, string Description, string ReturnUrl);

/// <summary>The provider's id for the payment, and the page where the person pays.</summary>
public record CheckoutSession(string ProviderPaymentId, string Url);

/// <summary>An event from the provider, already checked and translated into our own shape.</summary>
public record ProviderEvent(
    string EventId, string EventType, string ProviderPaymentId, long? AmountMinor, string? Currency, string? FailureReason);

/// <summary>SignatureValid is false for anything that was not proven to come from the provider.</summary>
public record WebhookParseResult(bool SignatureValid, ProviderEvent? Event, string? Error);

/// <summary>
/// The only part of the code that knows a specific payment company. A new provider (Stripe, for example) is a
/// new class that implements this interface; the endpoints, the rules and the tests do not change.
/// </summary>
public interface IPaymentProvider
{
    /// <summary>Stored with every payment, so it must stay the same: "stripe", "fake".</summary>
    string Name { get; }

    Task<CheckoutSession> CreateCheckoutAsync(CheckoutSessionRequest request, CancellationToken ct);

    /// <summary>Checks the signature and reads the event. Nothing is trusted before the signature is valid.</summary>
    WebhookParseResult ParseWebhook(string body, string? signatureHeader, DateTimeOffset now);
}

/// <summary>
/// A stand-in provider for development and tests: it creates no real payments, and the tests play the part of the
/// provider by sending signed events. It is refused in production (see Program.cs).
/// </summary>
public sealed class FakePaymentProvider(string webhookSecret) : IPaymentProvider
{
    public string Name => "fake";

    public Task<CheckoutSession> CreateCheckoutAsync(CheckoutSessionRequest request, CancellationToken ct)
    {
        var id = $"fake_{Guid.NewGuid():N}";
        return Task.FromResult(new CheckoutSession(id, $"https://pay.example.test/checkout/{id}"));
    }

    public WebhookParseResult ParseWebhook(string body, string? signatureHeader, DateTimeOffset now)
    {
        var signature = WebhookSignature.Verify(webhookSecret, signatureHeader, body, now);
        if (signature != SignatureResult.Valid) return new WebhookParseResult(false, null, $"Potpis: {signature}");

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return new WebhookParseResult(true, null, "Tijelo nije objekt.");

            var id = Text(root, "id");
            var type = Text(root, "type");
            var paymentId = Text(root, "paymentId");
            if (id is null || type is null || paymentId is null)
                return new WebhookParseResult(true, null, "Nedostaje id, type ili paymentId.");

            long? amount = root.TryGetProperty("amountMinor", out var a) && a.ValueKind == JsonValueKind.Number && a.TryGetInt64(out var minor)
                ? minor : null;
            return new WebhookParseResult(true,
                new ProviderEvent(id, type, paymentId, amount, Text(root, "currency"), Text(root, "failureReason")), null);
        }
        catch (JsonException)
        {
            return new WebhookParseResult(true, null, "Tijelo nije ispravan JSON.");
        }
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString() : null;
}
