using System.Net;
using System.Text;
using UfcX.Client;

namespace UfcX.Tests;

public class AuditTextsTests
{
    private static AuditEntry Entry(long id = 1, string? user = "Ana Admin", string action = "document.upload",
        string type = "document", long? entityId = 12) =>
        new(id, new DateTimeOffset(2026, 12, 21, 17, 30, 0, TimeSpan.Zero), 3, user, action, type, entityId);

    [Fact]
    public void Known_actions_have_croatian_names_and_unknown_ones_stay_as_they_are()
    {
        Assert.Equal("Učitan dokument", AuditTexts.ActionLabel("document.upload"));
        Assert.Equal("Obrisan dokument", AuditTexts.ActionLabel("document.delete"));
        Assert.Equal("Povučena suglasnost", AuditTexts.ActionLabel("consent.revoke"));
        Assert.Equal("Račun deaktiviran", AuditTexts.ActionLabel("user.deactivate"));
        Assert.Equal("Otkazan trening", AuditTexts.ActionLabel("session.cancel"));
        Assert.Equal("nesto.novo", AuditTexts.ActionLabel("nesto.novo"));
    }

    [Fact]
    public void The_thing_that_was_changed_is_named_with_its_number()
    {
        Assert.Equal("dokument #12", AuditTexts.EntityText("document", 12));
        Assert.Equal("član #4", AuditTexts.EntityText("member", 4));
        Assert.Equal("dokument", AuditTexts.EntityText("document", null));
        Assert.Equal("nesto #1", AuditTexts.EntityText("nesto", 1));
    }

    [Fact]
    public void The_line_shows_when_who_and_what_in_the_clubs_zone()
    {
        var zagreb = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zagreb");

        Assert.Equal("21.12.2026. 18:30 · Ana Admin · dokument #12", AuditTexts.Line(Entry(), zagreb));
        Assert.Equal("21.12.2026. 17:30 · Ana Admin · dokument #12", AuditTexts.Line(Entry(), TimeZoneInfo.Utc));
        Assert.Equal("21.12.2026. 17:30 · sustav · dokument #12", AuditTexts.Line(Entry(user: null), TimeZoneInfo.Utc));
        Assert.Equal("21.12.2026. 17:30 · sustav · dokument #12", AuditTexts.Line(Entry(user: " "), TimeZoneInfo.Utc));
    }

    [Fact]
    public void The_next_page_starts_below_the_smallest_id_and_only_when_this_page_was_full()
    {
        var full = Enumerable.Range(1, 3).Select(i => Entry(id: 100 - i)).ToList();

        Assert.Equal(97, AuditTexts.NextCursor(full, limit: 3));
        Assert.Null(AuditTexts.NextCursor(full, limit: 4));
        Assert.Null(AuditTexts.NextCursor([], limit: 3));
    }
}

public class RecordTextsTests
{
    [Fact]
    public void Only_an_admin_takes_things_back_and_a_consent_only_while_there_is_one()
    {
        Assert.True(RecordTexts.CanTakeBack(true));
        Assert.False(RecordTexts.CanTakeBack(false));
        Assert.True(RecordTexts.CanRevokeConsent(true, true));
        Assert.False(RecordTexts.CanRevokeConsent(true, false));
        Assert.False(RecordTexts.CanRevokeConsent(false, true));
    }

    [Fact]
    public void The_delete_confirmation_says_what_goes_with_the_scan()
    {
        Assert.Contains("liječnički pregled", RecordTexts.DeleteConfirm(DocumentTexts.MedicalExamKind));
        Assert.Contains("nedostaje suglasnost", RecordTexts.DeleteConfirm(DocumentTexts.MemberConsentKind));
        Assert.Contains("nedostaje suglasnost", RecordTexts.DeleteConfirm(DocumentTexts.GuardianConsentKind));
        Assert.Equal("Obrisati ovaj sken?", RecordTexts.DeleteConfirm("something-new"));
    }

    [Fact]
    public void The_revoke_confirmation_names_the_member_and_says_the_scans_stay()
    {
        var text = RecordTexts.RevokeConfirm("Ana Horvat");

        Assert.Contains("Ana Horvat", text);
        Assert.Contains("skenovi ostaju", text);
    }

    [Fact]
    public void The_reminder_result_counts_new_and_earlier_notices_and_says_when_there_is_nothing()
    {
        Assert.Equal("Nove obavijesti: 3. Već poslano ranije: 1.", RecordTexts.ReminderResult(new ReminderRunResult(3, 1)));
        Assert.Equal("Nove obavijesti: 0. Već poslano ranije: 2.", RecordTexts.ReminderResult(new ReminderRunResult(0, 2)));
        Assert.Contains("Nema ničega", RecordTexts.ReminderResult(new ReminderRunResult(0, 0)));
    }
}

public class StaffRecordsApiTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Authorization, string? Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request.Method, request.RequestUri!.PathAndQuery, request.Headers.Authorization?.ToString(),
                request.Content is null ? null : await request.Content.ReadAsStringAsync(ct)));
            return respond(request);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static async Task<(ApiClient Client, Handler Handler)> MakeAsync(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var tokens = new InMemoryTokenStore();
        await tokens.SaveAsync(new Session("tok", DateTimeOffset.UtcNow.AddHours(1)));
        var handler = new Handler(respond);
        return (new ApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") }, tokens), handler);
    }

    [Fact]
    public async Task The_audit_log_is_read_a_page_at_a_time()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK,
            "[{\"id\":9,\"occurredAt\":\"2026-12-21T17:30:00+00:00\",\"userId\":3,\"userName\":\"Ana\",\"action\":\"document.view\",\"entityType\":\"document\",\"entityId\":12}]"));

        var first = await client.GetAuditLogAsync();
        await client.GetAuditLogAsync(limit: 20, beforeId: 9, action: "document.view");

        Assert.Equal("/api/audit-log?limit=50", handler.Seen[0].Path);
        Assert.Equal("/api/audit-log?limit=20&beforeId=9&action=document.view", handler.Seen[1].Path);
        Assert.Equal("Bearer tok", handler.Seen[0].Authorization);
        var entry = first.Single();
        Assert.Equal(9, entry.Id);
        Assert.Equal("Ana", entry.UserName);
        Assert.Equal(12, entry.EntityId);
    }

    [Fact]
    public async Task Deleting_a_document_and_revoking_a_consent_use_their_own_addresses()
    {
        var (client, handler) = await MakeAsync(_ => new HttpResponseMessage(HttpStatusCode.NoContent));

        await client.DeleteDocumentAsync(12);
        await client.RevokeConsentsAsync(4);

        Assert.Equal(HttpMethod.Delete, handler.Seen[0].Method);
        Assert.Equal("/api/documents/12", handler.Seen[0].Path);
        Assert.Equal(HttpMethod.Post, handler.Seen[1].Method);
        Assert.Equal("/api/members/4/consents/revoke", handler.Seen[1].Path);
    }

    [Fact]
    public async Task Running_the_reminders_posts_and_reads_the_counts()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK, "{\"created\":3,\"alreadyExisting\":1}"));

        var result = await client.RunRemindersAsync();

        Assert.Equal(HttpMethod.Post, handler.Seen.Single().Method);
        Assert.Equal("/api/reminders/run", handler.Seen.Single().Path);
        Assert.Equal(3, result.Created);
        Assert.Equal(1, result.AlreadyExisting);
    }

    [Fact]
    public async Task The_servers_refusal_to_revoke_is_shown_as_it_is()
    {
        var (client, _) = await MakeAsync(_ => Json(HttpStatusCode.Conflict, "{\"title\":\"Clan nema aktivnu suglasnost.\",\"status\":409}"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.RevokeConsentsAsync(4));

        Assert.Equal(HttpStatusCode.Conflict, ex.Status);
        Assert.Contains("suglasnost", ex.Message);
    }
}
