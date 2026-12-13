using UfcX.Core.Payments;

namespace UfcX.Tests;

public class PaymentRulesTests
{
    private const string Secret = "whsec_test";
    private static readonly DateTimeOffset Now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);
    private static long Stamp(int secondsAgo = 0) => Now.ToUnixTimeSeconds() - secondsAgo;

    private static SignatureResult Verify(string? header, string body = "{\"a\":1}", int tolerance = 300) =>
        WebhookSignature.Verify(Secret, header, body, Now, tolerance);

    // ----- signature
    [Fact] public void A_correct_signature_is_valid() =>
        Assert.Equal(SignatureResult.Valid, Verify(WebhookSignature.Header(Secret, Stamp(), "{\"a\":1}")));

    [Fact] public void The_signature_is_the_same_every_time() =>
        Assert.Equal(WebhookSignature.Compute(Secret, 100, "x"), WebhookSignature.Compute(Secret, 100, "x"));

    [Fact] public void The_signature_matches_a_value_computed_independently() =>
        // HMAC-SHA256 with key "whsec_test" over the text "100.x", computed outside this code
        Assert.Equal("7cf367177b16b50bca5516bcb9837055364e3c3a33527ab6076441ba76608b78", WebhookSignature.Compute(Secret, 100, "x"));

    [Fact] public void A_changed_body_is_a_mismatch() =>
        Assert.Equal(SignatureResult.Mismatch, Verify(WebhookSignature.Header(Secret, Stamp(), "{\"a\":2}")));

    [Fact] public void A_wrong_secret_is_a_mismatch() =>
        Assert.Equal(SignatureResult.Mismatch, Verify(WebhookSignature.Header("other-secret", Stamp(), "{\"a\":1}")));

    [Fact] public void A_changed_timestamp_is_a_mismatch()
    {
        var sig = WebhookSignature.Compute(Secret, Stamp(), "{\"a\":1}");
        Assert.Equal(SignatureResult.Mismatch, Verify($"t={Stamp(10)},v1={sig}"));
    }

    [Fact] public void A_signature_of_the_wrong_length_is_a_mismatch() =>
        Assert.Equal(SignatureResult.Mismatch, Verify($"t={Stamp()},v1=abcd"));

    [Fact] public void An_old_but_correct_signature_is_expired() =>
        Assert.Equal(SignatureResult.Expired, Verify(WebhookSignature.Header(Secret, Stamp(301), "{\"a\":1}")));

    [Fact] public void A_signature_exactly_at_the_limit_is_still_valid() =>
        Assert.Equal(SignatureResult.Valid, Verify(WebhookSignature.Header(Secret, Stamp(300), "{\"a\":1}")));

    [Fact] public void A_timestamp_far_in_the_future_is_expired() =>
        Assert.Equal(SignatureResult.Expired, Verify(WebhookSignature.Header(Secret, Stamp(-301), "{\"a\":1}")));

    [Fact] public void An_old_timestamp_with_a_wrong_signature_is_a_mismatch_not_expired() =>
        Assert.Equal(SignatureResult.Mismatch, Verify($"t={Stamp(9999)},v1={new string('0', 64)}"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_missing_header_is_reported(string? header) => Assert.Equal(SignatureResult.Missing, Verify(header));

    [Theory]
    [InlineData("garbage")]
    [InlineData("t=abc,v1=ff")]
    [InlineData("t=100")]
    [InlineData("v1=ff")]
    [InlineData("t=-5,v1=ff")]
    public void A_malformed_header_is_reported(string header) => Assert.Equal(SignatureResult.Malformed, Verify(header));

    [Fact] public void With_several_signatures_one_correct_one_is_enough()
    {
        var good = WebhookSignature.Compute(Secret, Stamp(), "{\"a\":1}");
        Assert.Equal(SignatureResult.Valid, Verify($"t={Stamp()},v1={new string('0', 64)},v1={good}"));
    }

    // ----- state changes
    [Theory]
    [InlineData("pending", "succeeded", true)]
    [InlineData("pending", "failed", true)]
    [InlineData("pending", "cancelled", true)]
    [InlineData("succeeded", "refunded", true)]
    [InlineData("succeeded", "failed", false)]
    [InlineData("succeeded", "pending", false)]
    [InlineData("failed", "succeeded", false)]
    [InlineData("cancelled", "succeeded", false)]
    [InlineData("refunded", "succeeded", false)]
    [InlineData("pending", "refunded", false)]
    [InlineData("pending", "pending", false)]
    public void Only_sensible_status_changes_are_allowed(string from, string to, bool expected) =>
        Assert.Equal(expected, PaymentRules.CanMove(from, to));

    [Theory]
    [InlineData("payment.succeeded", PaymentOutcome.Succeeded)]
    [InlineData("payment.failed", PaymentOutcome.Failed)]
    [InlineData("payment.cancelled", PaymentOutcome.Cancelled)]
    [InlineData("payment.refunded", PaymentOutcome.Ignore)]
    [InlineData("customer.created", PaymentOutcome.Ignore)]
    [InlineData("", PaymentOutcome.Ignore)]
    public void Events_map_to_outcomes(string type, PaymentOutcome expected) => Assert.Equal(expected, PaymentRules.OutcomeOf(type));

    [Fact] public void An_event_without_a_type_is_ignored() => Assert.Equal(PaymentOutcome.Ignore, PaymentRules.OutcomeOf(null));

    // ----- amounts
    [Theory]
    [InlineData(50, 5000)]
    [InlineData(60.5, 6050)]
    [InlineData(0.01, 1)]
    [InlineData(19.99, 1999)]
    public void Amounts_become_cents(double amount, long expected) => Assert.Equal(expected, PaymentRules.ToMinorUnits((decimal)amount));

    [Fact] public void The_exact_amount_and_currency_match() => Assert.True(PaymentRules.AmountMatches(50m, "EUR", 5000, "EUR"));
    [Fact] public void The_currency_is_compared_without_case() => Assert.True(PaymentRules.AmountMatches(50m, "EUR", 5000, "eur"));
    [Fact] public void One_cent_less_is_a_mismatch() => Assert.False(PaymentRules.AmountMatches(50m, "EUR", 4999, "EUR"));
    [Fact] public void One_cent_more_is_a_mismatch() => Assert.False(PaymentRules.AmountMatches(50m, "EUR", 5001, "EUR"));
    [Fact] public void Another_currency_is_a_mismatch() => Assert.False(PaymentRules.AmountMatches(50m, "EUR", 5000, "USD"));
    [Fact] public void A_missing_amount_is_a_mismatch() => Assert.False(PaymentRules.AmountMatches(50m, "EUR", null, "EUR"));
    [Fact] public void A_missing_currency_is_a_mismatch() => Assert.False(PaymentRules.AmountMatches(50m, "EUR", 5000, null));

    // ----- who may pay
    [Theory]
    [InlineData("member", true, true)]
    [InlineData("guardian", true, true)]
    [InlineData("member", false, false)]
    [InlineData("guardian", false, false)]
    [InlineData("admin", true, false)]
    [InlineData("trainer", true, false)]
    [InlineData("admin", false, false)]
    public void Only_a_linked_member_or_guardian_pays_online(string role, bool linked, bool expected) =>
        Assert.Equal(expected, PaymentRules.CanStartCheckout([role], linked));

    [Fact] public void A_person_with_no_roles_cannot_pay() => Assert.False(PaymentRules.CanStartCheckout([], true));
    [Fact] public void A_trainer_who_is_also_a_linked_guardian_can_pay() => Assert.True(PaymentRules.CanStartCheckout(["trainer", "guardian"], true));

    // ----- unfinished payments
    [Fact] public void A_payment_started_a_minute_ago_still_blocks_a_new_one() => Assert.False(PaymentRules.IsStale(Now.AddMinutes(-1), Now));
    [Fact] public void A_payment_exactly_30_minutes_old_is_not_stale_yet() => Assert.False(PaymentRules.IsStale(Now.AddMinutes(-30), Now));
    [Fact] public void A_payment_older_than_30_minutes_is_stale() => Assert.True(PaymentRules.IsStale(Now.AddMinutes(-31), Now));

    // ----- return link
    [Theory]
    [InlineData("https://klub.example/placanje", true)]
    [InlineData("ufcx://payment-result", true)]
    [InlineData("http://klub.example/placanje", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https://user:pass@klub.example/x", false)]
    [InlineData("https://", false)]
    [InlineData("klub.example/placanje", false)]
    [InlineData("", false)]
    public void Only_an_https_or_app_link_is_accepted_as_the_return_address(string url, bool expected) =>
        Assert.Equal(expected, PaymentRules.IsSafeReturnUrl(url));

    [Fact] public void No_return_link_is_not_safe() => Assert.False(PaymentRules.IsSafeReturnUrl(null));
    [Fact] public void A_return_link_longer_than_500_characters_is_refused() => Assert.False(PaymentRules.IsSafeReturnUrl("https://klub.example/" + new string('a', 500)));

    // ----- texts
    [Fact] public void The_payment_page_text_names_the_period_and_not_the_person() =>
        Assert.Equal("Članarina 01.07.2026. – 31.07.2026.", PaymentRules.Describe(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31)));

    [Fact] public void The_success_notice_names_the_member_and_the_amount()
    {
        var (title, body) = PaymentRules.SucceededText("Ana Horvat", 50m, "EUR");
        Assert.Equal("Plaćanje uspjelo", title);
        Assert.Equal("Članarina za člana Ana Horvat je plaćena (50,00 EUR).", body);
    }

    [Fact] public void The_failure_notice_says_the_payment_can_be_repeated()
    {
        var (title, body) = PaymentRules.FailedText("Ana Horvat");
        Assert.Equal("Plaćanje nije uspjelo", title);
        Assert.Equal("Plaćanje članarine za člana Ana Horvat nije uspjelo. Možeš pokušati ponovno.", body);
    }
}
