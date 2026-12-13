using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Api.Payments;
using UfcX.Api.Reminders;
using UfcX.Core.Auth;
using UfcX.Core.Payments;

namespace UfcX.Api.Tests;

/// <summary>
/// The tests play two parts: the member who starts a payment, and the payment provider who afterwards
/// sends signed events to the webhook. Every test works in its own new club.
/// </summary>
[Collection(ApiCollection.Name)]
public class PaymentTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private sealed record Setup(long ClubId, long MemberId, long PeriodId, long MemberUserId, HttpClient Member, HttpClient Admin);

    /// <summary>A club with one member who has an account, and one unpaid period of 50 EUR.</summary>
    private async Task<Setup> NewSetupAsync()
    {
        var (clubId, memberId, periodId) = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();

            var plan = new FeePlan { ClubId = club.Id, Name = "One sport", MinSports = 1, MaxSports = 1, Amount = 50m, ValidFrom = Today.AddYears(-1) };
            var member = new Member { ClubId = club.Id, FullName = "Ana Horvat", DateOfBirth = new DateOnly(1995, 5, 5), JoinedOn = Today.AddMonths(-6) };
            db.FeePlans.Add(plan);
            db.Members.Add(member);
            await db.SaveChangesAsync();

            var period = new MembershipPeriod
            {
                ClubId = club.Id, MemberId = member.Id, PlanId = plan.Id, SportsCount = 1,
                ValidFrom = Today, ValidUntil = Today.AddMonths(1).AddDays(-1), AmountDue = 50m, Status = PeriodStatus.Pending
            };
            db.MembershipPeriods.Add(period);
            await db.SaveChangesAsync();
            return (club.Id, member.Id, period.Id);
        });

        var memberEmail = NewEmail();
        var memberUserId = await fixture.AddUserInClubAsync(memberEmail, Password, ClubRoles.Member, clubId);
        await fixture.WithDbAsync(async db =>
        {
            db.MemberUserLinks.Add(new MemberUserLink { ClubId = clubId, MemberId = memberId, UserId = memberUserId, AccessAs = ClubRoles.Member });
            await db.SaveChangesAsync();
        });
        var adminEmail = NewEmail();
        await fixture.AddUserInClubAsync(adminEmail, Password, ClubRoles.Admin, clubId);

        return new Setup(clubId, memberId, periodId, memberUserId, await SignInAsync(memberEmail), await SignInAsync(adminEmail));
    }

    private static Task<HttpResponseMessage> StartAsync(HttpClient client, long periodId, string returnUrl = "https://klub.example/placeno") =>
        client.PostAsJsonAsync($"/api/membership-periods/{periodId}/checkout", new StartCheckoutRequest(returnUrl));

    /// <summary>Starts a payment as the member and returns what the provider would know about it.</summary>
    private static async Task<(long PaymentId, string ProviderPaymentId)> StartedAsync(Setup s, ApiFixture f)
    {
        var response = await StartAsync(s.Member, s.PeriodId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var started = (await response.Content.ReadFromJsonAsync<CheckoutResponse>())!;
        var providerId = await f.WithDbAsync(db => db.Payments.Where(p => p.Id == started.PaymentId).Select(p => p.ProviderPaymentId!).FirstAsync());
        return (started.PaymentId, providerId);
    }

    private static string EventBody(string id, string type, string providerPaymentId, long? amountMinor = 5000, string? currency = "EUR", string? failureReason = null) =>
        JsonSerializer.Serialize(new { id, type, paymentId = providerPaymentId, amountMinor, currency, failureReason });

    private static string NewEventId() => $"evt_{Guid.NewGuid():N}";

    /// <summary>Sends an event the way the provider does: no token, a signature in the header.</summary>
    private async Task<HttpResponseMessage> SendWebhookAsync(string body, string? header = null, bool sign = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        if (sign)
            request.Headers.Add("X-Payment-Signature",
                header ?? WebhookSignature.Header(ApiFixture.WebhookSecret, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), body));
        return await fixture.CreateClient().SendAsync(request);
    }

    private Task<Payment> PaymentAsync(long id) => fixture.WithDbAsync(db => db.Payments.AsNoTracking().FirstAsync(p => p.Id == id));
    private Task<MembershipPeriod> PeriodAsync(long id) => fixture.WithDbAsync(db => db.MembershipPeriods.AsNoTracking().FirstAsync(p => p.Id == id));

    private static async Task<List<NotificationInfo>> NoticesAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<NotificationInfo>>("/api/notifications"))!;

    // ---------- starting a payment

    [Fact]
    public async Task A_member_starts_a_card_payment_for_their_own_unpaid_period()
    {
        var s = await NewSetupAsync();

        var response = await StartAsync(s.Member, s.PeriodId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var started = (await response.Content.ReadFromJsonAsync<CheckoutResponse>())!;
        Assert.StartsWith("https://", started.CheckoutUrl);
        var payment = await PaymentAsync(started.PaymentId);
        Assert.Equal("pending", payment.Status);
        Assert.Equal("card", payment.Method);
        Assert.Equal("fake", payment.Provider);
        Assert.Equal(50m, payment.Amount);           // from the database
        Assert.Equal(s.MemberUserId, payment.PayerUserId);
        Assert.NotNull(payment.ProviderPaymentId);
        Assert.Equal("pending", (await PeriodAsync(s.PeriodId)).Status);   // the browser cannot make it paid
    }

    [Fact]
    public async Task Nobody_but_the_linked_member_can_start_a_payment_for_a_period()
    {
        var s = await NewSetupAsync();
        var other = await NewSetupAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await StartAsync(s.Admin, s.PeriodId)).StatusCode);      // an admin collects cash
        Assert.Equal(HttpStatusCode.NotFound, (await StartAsync(other.Member, s.PeriodId)).StatusCode); // another club
        Assert.Equal(HttpStatusCode.Unauthorized, (await StartAsync(fixture.CreateClient(), s.PeriodId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await StartAsync(s.Member, 999_999_999)).StatusCode);
    }

    [Theory]
    [InlineData("http://klub.example/placeno")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    public async Task A_return_address_that_is_not_https_is_refused(string returnUrl)
    {
        var s = await NewSetupAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await StartAsync(s.Member, s.PeriodId, returnUrl)).StatusCode);
    }

    [Fact]
    public async Task The_apps_own_link_is_accepted_as_a_return_address()
    {
        var s = await NewSetupAsync();

        Assert.Equal(HttpStatusCode.OK, (await StartAsync(s.Member, s.PeriodId, "ufcx://payment-result")).StatusCode);
    }

    [Fact]
    public async Task A_period_that_is_already_paid_cannot_be_paid_again()
    {
        var s = await NewSetupAsync();
        await s.Admin.PostAsync($"/api/membership-periods/{s.PeriodId}/cash-payment", null);

        Assert.Equal(HttpStatusCode.Conflict, (await StartAsync(s.Member, s.PeriodId)).StatusCode);
    }

    [Fact]
    public async Task A_second_attempt_is_refused_while_the_first_is_fresh_and_allowed_when_it_went_stale()
    {
        var s = await NewSetupAsync();
        var (firstId, _) = await StartedAsync(s, fixture);

        Assert.Equal(HttpStatusCode.Conflict, (await StartAsync(s.Member, s.PeriodId)).StatusCode);

        await fixture.WithDbAsync(async db =>
        {
            (await db.Payments.FindAsync(firstId))!.CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-40);
            await db.SaveChangesAsync();
        });
        var again = await StartAsync(s.Member, s.PeriodId);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal("cancelled", (await PaymentAsync(firstId)).Status);
    }

    // ---------- the webhook: success

    [Fact]
    public async Task A_signed_success_event_marks_the_payment_and_the_period_paid_and_tells_the_member()
    {
        var s = await NewSetupAsync();
        var (paymentId, providerId) = await StartedAsync(s, fixture);

        var response = await SendWebhookAsync(EventBody(NewEventId(), "payment.succeeded", providerId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payment = await PaymentAsync(paymentId);
        Assert.Equal("succeeded", payment.Status);
        Assert.NotNull(payment.PaidAt);
        Assert.Equal("paid", (await PeriodAsync(s.PeriodId)).Status);
        var notice = Assert.Single(await NoticesAsync(s.Member));
        Assert.Equal("payment_succeeded", notice.Type);
        Assert.Contains("Ana Horvat", notice.Body);
        Assert.Contains("50,00 EUR", notice.Body);
    }

    [Fact]
    public async Task The_same_event_sent_again_changes_nothing_and_is_stored_once()
    {
        var s = await NewSetupAsync();
        var (paymentId, providerId) = await StartedAsync(s, fixture);
        var eventId = NewEventId();
        var body = EventBody(eventId, "payment.succeeded", providerId);

        var first = await SendWebhookAsync(body);
        var second = await SendWebhookAsync(body);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("duplicate", (await second.Content.ReadFromJsonAsync<WebhookResponse>())!.Status);
        Assert.Equal(1, await fixture.WithDbAsync(db => db.PaymentProviderEvents.CountAsync(e => e.EventId == eventId)));
        Assert.Single(await NoticesAsync(s.Member));
        Assert.Equal("succeeded", (await PaymentAsync(paymentId)).Status);
    }

    [Fact]
    public async Task Another_success_event_for_a_payment_that_is_already_paid_does_not_notify_twice()
    {
        var s = await NewSetupAsync();
        var (_, providerId) = await StartedAsync(s, fixture);

        await SendWebhookAsync(EventBody(NewEventId(), "payment.succeeded", providerId));
        var second = await SendWebhookAsync(EventBody(NewEventId(), "payment.succeeded", providerId));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Single(await NoticesAsync(s.Member));
    }

    [Fact]
    public async Task The_event_is_kept_exactly_as_received_and_marked_handled()
    {
        var s = await NewSetupAsync();
        var (paymentId, providerId) = await StartedAsync(s, fixture);
        var eventId = NewEventId();

        await SendWebhookAsync(EventBody(eventId, "payment.succeeded", providerId));

        var saved = await fixture.WithDbAsync(db => db.PaymentProviderEvents.AsNoTracking().FirstAsync(e => e.EventId == eventId));
        Assert.Equal("fake", saved.Provider);
        Assert.Equal("payment.succeeded", saved.EventType);
        Assert.NotNull(saved.ProcessedAt);
        Assert.Null(saved.ProcessingError);
        Assert.Equal(paymentId, saved.PaymentId);
        Assert.Contains(providerId, saved.Payload);
    }

    // ---------- the webhook: refused

    [Fact]
    public async Task An_event_with_a_wrong_missing_or_old_signature_is_refused_and_changes_nothing()
    {
        var s = await NewSetupAsync();
        var (paymentId, providerId) = await StartedAsync(s, fixture);
        var eventId = NewEventId();
        var body = EventBody(eventId, "payment.succeeded", providerId);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var wrongSecret = await SendWebhookAsync(body, WebhookSignature.Header("not-the-secret", now, body));
        var missing = await SendWebhookAsync(body, sign: false);
        var old = await SendWebhookAsync(body, WebhookSignature.Header(ApiFixture.WebhookSecret, now - 3600, body));
        var changedBody = await SendWebhookAsync(body + " ", WebhookSignature.Header(ApiFixture.WebhookSecret, now, body));

        Assert.Equal(HttpStatusCode.BadRequest, wrongSecret.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, old.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, changedBody.StatusCode);
        Assert.Equal("pending", (await PaymentAsync(paymentId)).Status);
        Assert.Equal("pending", (await PeriodAsync(s.PeriodId)).Status);
        Assert.Equal(0, await fixture.WithDbAsync(db => db.PaymentProviderEvents.CountAsync(e => e.EventId == eventId)));
    }

    [Fact]
    public async Task A_signed_body_that_is_not_json_or_lacks_fields_is_refused()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await SendWebhookAsync("this is not json")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendWebhookAsync("{\"id\":\"evt_1\"}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendWebhookAsync("[1,2]")).StatusCode);
    }

    [Fact]
    public async Task A_body_over_the_size_limit_is_refused()
    {
        var huge = "{\"id\":\"" + new string('a', 70_000) + "\"}";

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await SendWebhookAsync(huge)).StatusCode);
    }

    [Fact]
    public async Task A_payment_of_the_wrong_amount_or_currency_is_not_accepted_and_is_flagged()
    {
        var s = await NewSetupAsync();
        var (paymentId, providerId) = await StartedAsync(s, fixture);
        var eventId = NewEventId();

        var response = await SendWebhookAsync(EventBody(eventId, "payment.succeeded", providerId, amountMinor: 100));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("needs_attention", (await response.Content.ReadFromJsonAsync<WebhookResponse>())!.Status);
        Assert.Equal("pending", (await PaymentAsync(paymentId)).Status);
        Assert.Equal("pending", (await PeriodAsync(s.PeriodId)).Status);
        var saved = await fixture.WithDbAsync(db => db.PaymentProviderEvents.AsNoTracking().FirstAsync(e => e.EventId == eventId));
        Assert.NotNull(saved.ProcessingError);

        var wrongCurrency = await SendWebhookAsync(EventBody(NewEventId(), "payment.succeeded", providerId, currency: "USD"));
        Assert.Equal("needs_attention", (await wrongCurrency.Content.ReadFromJsonAsync<WebhookResponse>())!.Status);
        Assert.Equal("pending", (await PaymentAsync(paymentId)).Status);
    }

    [Fact]
    public async Task An_event_for_an_unknown_payment_is_kept_open_so_the_provider_tries_again()
    {
        var eventId = NewEventId();

        var response = await SendWebhookAsync(EventBody(eventId, "payment.succeeded", "fake_does_not_exist"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var saved = await fixture.WithDbAsync(db => db.PaymentProviderEvents.AsNoTracking().FirstAsync(e => e.EventId == eventId));
        Assert.Null(saved.ProcessedAt);
        Assert.NotNull(saved.ProcessingError);
    }

    [Fact]
    public async Task An_event_that_is_not_about_payments_is_stored_and_ignored()
    {
        var s = await NewSetupAsync();
        var (paymentId, providerId) = await StartedAsync(s, fixture);
        var eventId = NewEventId();

        var response = await SendWebhookAsync(EventBody(eventId, "customer.created", providerId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("pending", (await PaymentAsync(paymentId)).Status);
        Assert.NotNull((await fixture.WithDbAsync(db => db.PaymentProviderEvents.AsNoTracking().FirstAsync(e => e.EventId == eventId))).ProcessedAt);
    }

    // ---------- the webhook: failure and cancellation

    [Fact]
    public async Task A_failed_payment_keeps_the_period_open_tells_the_payer_and_can_be_tried_again()
    {
        var s = await NewSetupAsync();
        var (paymentId, providerId) = await StartedAsync(s, fixture);

        await SendWebhookAsync(EventBody(NewEventId(), "payment.failed", providerId, failureReason: "card_declined"));

        var payment = await PaymentAsync(paymentId);
        Assert.Equal("failed", payment.Status);
        Assert.Equal("card_declined", payment.FailureReason);
        Assert.Equal("pending", (await PeriodAsync(s.PeriodId)).Status);
        Assert.Equal("payment_failed", Assert.Single(await NoticesAsync(s.Member)).Type);
        Assert.Equal(HttpStatusCode.OK, (await StartAsync(s.Member, s.PeriodId)).StatusCode);
    }

    [Fact]
    public async Task A_cancelled_payment_is_closed_without_a_notice()
    {
        var s = await NewSetupAsync();
        var (paymentId, providerId) = await StartedAsync(s, fixture);

        await SendWebhookAsync(EventBody(NewEventId(), "payment.cancelled", providerId));

        Assert.Equal("cancelled", (await PaymentAsync(paymentId)).Status);
        Assert.Empty(await NoticesAsync(s.Member));
    }

    [Fact]
    public async Task A_success_event_for_a_payment_that_already_failed_is_flagged_and_not_applied()
    {
        var s = await NewSetupAsync();
        var (paymentId, providerId) = await StartedAsync(s, fixture);
        await SendWebhookAsync(EventBody(NewEventId(), "payment.failed", providerId));

        var response = await SendWebhookAsync(EventBody(NewEventId(), "payment.succeeded", providerId));

        Assert.Equal("needs_attention", (await response.Content.ReadFromJsonAsync<WebhookResponse>())!.Status);
        Assert.Equal("failed", (await PaymentAsync(paymentId)).Status);
        Assert.Equal("pending", (await PeriodAsync(s.PeriodId)).Status);
    }

    [Fact]
    public async Task Success_for_a_period_that_was_cancelled_meanwhile_keeps_the_payment_and_flags_it()
    {
        var s = await NewSetupAsync();
        var (paymentId, providerId) = await StartedAsync(s, fixture);
        await fixture.WithDbAsync(async db =>
        {
            (await db.MembershipPeriods.FindAsync(s.PeriodId))!.Status = PeriodStatus.Cancelled;
            await db.SaveChangesAsync();
        });

        var response = await SendWebhookAsync(EventBody(NewEventId(), "payment.succeeded", providerId));

        Assert.Equal("needs_attention", (await response.Content.ReadFromJsonAsync<WebhookResponse>())!.Status);
        Assert.Equal("succeeded", (await PaymentAsync(paymentId)).Status);   // the money did arrive
        Assert.Equal("cancelled", (await PeriodAsync(s.PeriodId)).Status);
    }

    // ---------- looking at a payment

    [Fact]
    public async Task The_payer_and_an_admin_can_see_the_payment_and_nobody_else_can()
    {
        var s = await NewSetupAsync();
        var other = await NewSetupAsync();
        var (paymentId, _) = await StartedAsync(s, fixture);

        var byMember = await s.Member.GetAsync($"/api/payments/{paymentId}");
        var byAdmin = await s.Admin.GetAsync($"/api/payments/{paymentId}");

        Assert.Equal(HttpStatusCode.OK, byMember.StatusCode);
        Assert.Equal(HttpStatusCode.OK, byAdmin.StatusCode);
        var info = (await byMember.Content.ReadFromJsonAsync<PaymentInfo>())!;
        Assert.Equal("pending", info.Status);
        Assert.Equal(50m, info.Amount);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Member.GetAsync($"/api/payments/{paymentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync($"/api/payments/{paymentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().GetAsync($"/api/payments/{paymentId}")).StatusCode);
    }

    [Fact]
    public async Task After_the_webhook_the_app_sees_the_payment_as_succeeded()
    {
        var s = await NewSetupAsync();
        var (paymentId, providerId) = await StartedAsync(s, fixture);
        await SendWebhookAsync(EventBody(NewEventId(), "payment.succeeded", providerId));

        var info = (await s.Member.GetFromJsonAsync<PaymentInfo>($"/api/payments/{paymentId}"))!;

        Assert.Equal("succeeded", info.Status);
        Assert.NotNull(info.PaidAt);
    }
}
