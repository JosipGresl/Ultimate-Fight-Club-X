using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Api.Notifications;
using UfcX.Core.Fees;
using UfcX.Core.Payments;

namespace UfcX.Api.Payments;

/// <summary>
/// Paying a membership online. The server never trusts the browser or the app to say that something was paid:
/// the period becomes paid only when the provider's signed webhook says so.
/// </summary>
public static class PaymentEndpoints
{
    private const int MaxWebhookBytes = 64 * 1024;
    private const string SignatureHeader = "X-Payment-Signature";

    public static void MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");
        api.MapPost("/membership-periods/{periodId:long}/checkout", Checkout).RequireAuthorization();
        api.MapGet("/payments/{id:long}", Get).RequireAuthorization();
        // Called by the provider, not by a person: it has no token, and the signature is its proof.
        api.MapPost("/payments/webhook", Webhook).AllowAnonymous().DisableAntiforgery();
    }

    private static IResult Problem(string title, int status) => Results.Problem(title: title, statusCode: status);

    // ----- starting a payment ---------------------------------------------------------------

    private static async Task<IResult> Checkout(
        long periodId, StartCheckoutRequest request, UfcxDbContext db, ClaimsPrincipal user,
        IServiceProvider services, TimeProvider time, CancellationToken ct)
    {
        var provider = services.GetService<IPaymentProvider>();
        if (provider is null) return Problem("Online plaćanje nije omogućeno.", StatusCodes.Status503ServiceUnavailable);

        var clubId = user.GetClubId();
        var userId = user.GetUserId();

        var period = await db.MembershipPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.ClubId == clubId, ct);
        if (period is null) return Results.NotFound();

        var linked = await db.MemberUserLinks.AnyAsync(l => l.ClubId == clubId && l.MemberId == period.MemberId && l.UserId == userId, ct);
        // Someone else's period looks like no period at all.
        if (!PaymentRules.CanStartCheckout(user.GetRoles(), linked)) return Results.NotFound();

        if (!PaymentRules.IsSafeReturnUrl(request.ReturnUrl))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["returnUrl"] = ["Mora biti https adresa ili poveznica aplikacije."] });
        if (period.Status != PeriodStatus.Pending)
            return Problem("Ovo razdoblje nije na čekanju za uplatu.", StatusCodes.Status409Conflict);

        var now = time.GetUtcNow();

        // An unfinished attempt blocks a new one only for a while; after that it is closed and a new one may start.
        var open = await db.Payments.FirstOrDefaultAsync(p => p.MembershipPeriodId == periodId && p.Status == PaymentStatus.Pending, ct);
        if (open is not null)
        {
            if (!PaymentRules.IsStale(open.CreatedAt, now))
                return Problem("Plaćanje je već pokrenuto. Pokušaj ponovno za nekoliko minuta.", StatusCodes.Status409Conflict);
            open.Status = PaymentStatus.Cancelled;
            await db.SaveChangesAsync(ct);
        }

        // The amount always comes from the database, never from the caller.
        var payment = new Payment
        {
            ClubId = clubId, MembershipPeriodId = periodId, Amount = period.AmountDue, Currency = period.Currency,
            Method = PaymentMethod.Card, Provider = provider.Name, Status = PaymentStatus.Pending,
            PayerUserId = userId, CreatedAt = now
        };
        db.Payments.Add(payment);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problem("Plaćanje je već pokrenuto.", StatusCodes.Status409Conflict);
        }

        try
        {
            var session = await provider.CreateCheckoutAsync(new CheckoutSessionRequest(
                payment.Id, payment.Amount, payment.Currency,
                PaymentRules.Describe(period.ValidFrom, period.ValidUntil), request.ReturnUrl!), ct);
            payment.ProviderPaymentId = session.ProviderPaymentId;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new CheckoutResponse(payment.Id, session.Url));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            services.GetRequiredService<ILoggerFactory>().CreateLogger("Payments").LogError(ex, "Checkout failed for payment {PaymentId}", payment.Id);
            payment.Status = PaymentStatus.Failed;
            payment.FailureReason = "Pružatelj plaćanja nije dostupan.";
            await db.SaveChangesAsync(CancellationToken.None);
            return Problem("Pružatelj plaćanja trenutno nije dostupan.", StatusCodes.Status502BadGateway);
        }
    }

    /// <summary>The app asks this after the person comes back from the payment page.</summary>
    private static async Task<IResult> Get(long id, UfcxDbContext db, ClaimsPrincipal user, CancellationToken ct)
    {
        var clubId = user.GetClubId();
        var userId = user.GetUserId();

        var payment = await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.ClubId == clubId, ct);
        if (payment is null) return Results.NotFound();

        var memberId = await db.MembershipPeriods.Where(p => p.Id == payment.MembershipPeriodId).Select(p => p.MemberId).FirstAsync(ct);
        var linked = await db.MemberUserLinks.AnyAsync(l => l.ClubId == clubId && l.MemberId == memberId && l.UserId == userId, ct);
        if (!(linked || FeeAccess.CanManage(user.GetRoles()))) return Results.NotFound();

        return Results.Ok(new PaymentInfo(payment.Id, payment.MembershipPeriodId, payment.Method, payment.Status,
            payment.Amount, payment.Currency, payment.PaidAt, payment.FailureReason));
    }

    // ----- the provider's webhook -----------------------------------------------------------

    private static async Task<string?> ReadBodyAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength > MaxWebhookBytes) return null;

        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxWebhookBytes) return null;
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static async Task<IResult> Webhook(
        HttpRequest request, UfcxDbContext db, IServiceProvider services, TimeProvider time, CancellationToken ct)
    {
        var provider = services.GetService<IPaymentProvider>();
        if (provider is null) return Results.NotFound();
        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger("Payments");

        var body = await ReadBodyAsync(request, ct);
        if (body is null) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        var now = time.GetUtcNow();
        var parsed = provider.ParseWebhook(body, request.Headers[SignatureHeader].FirstOrDefault(), now);
        if (!parsed.SignatureValid)
        {
            // The caller is told nothing about why.
            log.LogWarning("Webhook refused: {Error}", parsed.Error);
            return Results.BadRequest();
        }
        if (parsed.Event is not { } ev)
        {
            log.LogWarning("Webhook unreadable: {Error}", parsed.Error);
            return Results.BadRequest();
        }

        // Every event is kept exactly as received, once. The provider sends the same event again if it is not
        // sure we got it, so one that is already here and already handled is answered and nothing else happens.
        var inserted = await db.Database.SqlQuery<long>($"""
            INSERT INTO payment_provider_events (provider, event_id, event_type, payload)
            VALUES ({provider.Name}, {ev.EventId}, {ev.EventType}, CAST({body} AS jsonb))
            ON CONFLICT (provider, event_id) DO NOTHING
            RETURNING id AS "Value"
            """).ToListAsync(ct);

        long eventRowId;
        if (inserted.Count == 1)
        {
            eventRowId = inserted[0];
        }
        else
        {
            var existing = await db.PaymentProviderEvents.AsNoTracking()
                .FirstAsync(e => e.Provider == provider.Name && e.EventId == ev.EventId, ct);
            if (existing.ProcessedAt is not null) return Results.Ok(new WebhookResponse("duplicate"));
            eventRowId = existing.Id;   // an earlier attempt did not finish: handle it now
        }

        var result = await ProcessAsync(db, provider.Name, ev, now, ct);

        if (result.Retry)
        {
            // Not handled: it stays open, and the provider will send it again.
            await db.PaymentProviderEvents.Where(e => e.Id == eventRowId)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.ProcessingError, result.Error), ct);
            return Problem(result.Error ?? "Obrada nije završena.", StatusCodes.Status409Conflict);
        }

        await db.PaymentProviderEvents.Where(e => e.Id == eventRowId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(e => e.ProcessedAt, now)
                .SetProperty(e => e.ProcessingError, result.Error)
                .SetProperty(e => e.PaymentId, result.PaymentId), ct);

        if (result.Error is not null) log.LogError("Payment event {EventId} needs attention: {Error}", ev.EventId, result.Error);
        return Results.Ok(new WebhookResponse(result.Error is null ? "ok" : "needs_attention"));
    }

    /// <param name="Error">What an administrator should look at; null when everything went normally.</param>
    /// <param name="Retry">True when the provider should send the event again.</param>
    private sealed record ProcessResult(string? Error, long? PaymentId, bool Retry = false);

    private static async Task<ProcessResult> ProcessAsync(
        UfcxDbContext db, string providerName, ProviderEvent ev, DateTimeOffset now, CancellationToken ct)
    {
        var outcome = PaymentRules.OutcomeOf(ev.EventType);
        if (outcome == PaymentOutcome.Ignore) return new ProcessResult(null, null);

        var payment = await db.Payments.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Provider == providerName && p.ProviderPaymentId == ev.ProviderPaymentId, ct);
        // It can arrive before we have saved the provider's id: answering with an error makes the provider try again.
        if (payment is null) return new ProcessResult("Nepoznato plaćanje.", null, Retry: true);

        var target = outcome switch
        {
            PaymentOutcome.Succeeded => PaymentStatus.Succeeded,
            PaymentOutcome.Failed => PaymentStatus.Failed,
            _ => PaymentStatus.Cancelled
        };

        if (outcome == PaymentOutcome.Succeeded &&
            !PaymentRules.AmountMatches(payment.Amount, payment.Currency, ev.AmountMinor, ev.Currency))
            return new ProcessResult("Plaćeni iznos ili valuta ne odgovaraju zahtjevu.", payment.Id);

        if (payment.Status == target) return new ProcessResult(null, payment.Id);   // the same news again
        if (!PaymentRules.CanMove(payment.Status, target))
            return new ProcessResult(
                $"Događaj '{ev.EventType}' stigao je za plaćanje u stanju '{payment.Status}'.", payment.Id);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Only a payment that is still pending is changed, so two events at the same moment cannot both win.
        var changed = target == PaymentStatus.Succeeded
            ? await db.Payments.Where(p => p.Id == payment.Id && p.Status == PaymentStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PaymentStatus.Succeeded).SetProperty(p => p.PaidAt, now), ct)
            : await db.Payments.Where(p => p.Id == payment.Id && p.Status == PaymentStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, target)
                    .SetProperty(p => p.FailureReason, Truncate(ev.FailureReason, 300)), ct);
        if (changed == 0) return new ProcessResult(null, payment.Id);

        string? error = null;
        var period = await db.MembershipPeriods.AsNoTracking().FirstAsync(p => p.Id == payment.MembershipPeriodId, ct);
        var memberName = await db.Members.Where(m => m.Id == period.MemberId).Select(m => m.FullName).FirstAsync(ct);

        if (target == PaymentStatus.Succeeded)
        {
            var paid = await db.MembershipPeriods.Where(p => p.Id == period.Id && p.Status == PeriodStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PeriodStatus.Paid), ct);
            // The money has arrived, so the payment stays succeeded; someone has to sort out the period.
            if (paid == 0) error = "Plaćanje je uspjelo, ali razdoblje više nije bilo na čekanju.";

            var (title, text) = PaymentRules.SucceededText(memberName, payment.Amount, payment.Currency);
            var recipients = await (
                    from l in db.MemberUserLinks
                    where l.ClubId == payment.ClubId && l.MemberId == period.MemberId
                    join u in db.AppUsers on l.UserId equals u.Id
                    where u.IsActive
                    select l.UserId)
                .Distinct().ToListAsync(ct);
            foreach (var userId in recipients)
                await NotificationWriter.TryWriteAsync(db, payment.ClubId, userId, period.MemberId, NotificationTypes.PaymentSucceeded,
                    title, text, null, $"payment_succeeded:payment-{payment.Id}", ct);
        }
        else if (target == PaymentStatus.Failed && payment.PayerUserId is { } payer)
        {
            var (title, text) = PaymentRules.FailedText(memberName);
            await NotificationWriter.TryWriteAsync(db, payment.ClubId, payer, period.MemberId, NotificationTypes.PaymentFailed,
                title, text, null, $"payment_failed:payment-{payment.Id}", ct);
        }

        await tx.CommitAsync(ct);
        return new ProcessResult(error, payment.Id);
    }

    private static string? Truncate(string? value, int max) =>
        value is null ? null : value.Length <= max ? value : value[..max];
}
