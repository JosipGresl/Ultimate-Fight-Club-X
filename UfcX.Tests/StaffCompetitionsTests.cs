using System.Net;
using System.Text;
using UfcX.Client;

namespace UfcX.Tests;

public class CompetitionFormTests
{
    private static readonly DateOnly Start = new(2027, 3, 20);

    private static CompetitionForm Form(
        string? name = "Zagreb Open", string? location = "Zagreb", DateOnly? start = null, DateOnly? end = null,
        DateOnly? deadline = null, string? description = null, string? url = null, long? sport = null) =>
        new(name, location, start ?? Start, end, deadline, description, url, sport);

    [Fact]
    public void A_good_form_becomes_a_trimmed_request_and_empty_texts_become_nothing()
    {
        var ok = CompetitionTexts.TryBuild(
            Form(name: "  Zagreb Open ", location: "  ", description: "", url: " https://smoothcomp.com/event/1 ",
                end: new DateOnly(2027, 3, 21), deadline: new DateOnly(2027, 3, 10), sport: 4),
            out var request, out var error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal("Zagreb Open", request!.Name);
        Assert.Null(request.Location);
        Assert.Null(request.Description);
        Assert.Equal("https://smoothcomp.com/event/1", request.ExternalUrl);
        Assert.Equal(new DateOnly(2027, 3, 21), request.EndsOn);
        Assert.Equal(new DateOnly(2027, 3, 10), request.RegistrationDeadline);
        Assert.Equal(4L, request.SportId!.Value);
    }

    [Fact]
    public void The_name_is_required_and_has_a_limit()
    {
        Assert.False(CompetitionTexts.TryBuild(Form(name: null), out var none, out var e1));
        Assert.Null(none);
        Assert.Contains("Naziv", e1);
        Assert.False(CompetitionTexts.TryBuild(Form(name: "   "), out _, out _));
        Assert.True(CompetitionTexts.TryBuild(Form(name: new string('a', 200)), out _, out _));
        Assert.False(CompetitionTexts.TryBuild(Form(name: new string('a', 201)), out _, out _));
    }

    [Fact]
    public void The_dates_must_make_sense()
    {
        Assert.False(CompetitionTexts.TryBuild(Form(end: Start.AddDays(-1)), out _, out var e1));
        Assert.Contains("Kraj", e1);
        Assert.True(CompetitionTexts.TryBuild(Form(end: Start), out _, out _));

        Assert.False(CompetitionTexts.TryBuild(Form(deadline: Start.AddDays(1)), out _, out var e2));
        Assert.Contains("Rok prijave", e2);
        Assert.True(CompetitionTexts.TryBuild(Form(deadline: Start), out _, out _));
    }

    [Fact]
    public void Only_a_plain_https_link_is_accepted()
    {
        Assert.True(CompetitionTexts.TryBuild(Form(url: "https://smoothcomp.com/en/event/12345"), out _, out _));
        Assert.True(CompetitionTexts.TryBuild(Form(url: null), out _, out _));
        Assert.True(CompetitionTexts.TryBuild(Form(url: "  "), out _, out _));

        foreach (var bad in new[] { "http://smoothcomp.com", "javascript:alert(1)", "smoothcomp.com", "https://user:pw@smoothcomp.com", "https://" + new string('a', 500) + ".com" })
        {
            Assert.False(CompetitionTexts.TryBuild(Form(url: bad), out _, out var error));
            Assert.Contains("https", error);
        }
    }

    [Fact]
    public void The_location_and_description_have_limits()
    {
        Assert.True(CompetitionTexts.TryBuild(Form(location: new string('a', 200)), out _, out _));
        Assert.False(CompetitionTexts.TryBuild(Form(location: new string('a', 201)), out _, out var e1));
        Assert.Contains("Mjesto", e1);
        Assert.True(CompetitionTexts.TryBuild(Form(description: new string('a', 2000)), out _, out _));
        Assert.False(CompetitionTexts.TryBuild(Form(description: new string('a', 2001)), out _, out var e2));
        Assert.Contains("Opis", e2);
    }
}

public class CompetitionTextsTests
{
    private static CompetitionInfo Comp(long id, string phase, DateOnly start, bool published = true, string name = "N",
        string? location = null, long? sport = null) =>
        new(id, name, location, start, null, null, null, null, sport, published, phase);

    [Fact]
    public void Running_and_upcoming_come_first_soonest_first_and_finished_last_latest_first()
    {
        var list = new List<CompetitionInfo>
        {
            Comp(1, "Finished", new DateOnly(2026, 1, 10)),
            Comp(2, "RegistrationOpen", new DateOnly(2027, 5, 1)),
            Comp(3, "Finished", new DateOnly(2026, 6, 10)),
            Comp(4, "InProgress", new DateOnly(2026, 12, 20)),
            Comp(5, "RegistrationClosed", new DateOnly(2027, 2, 1))
        };

        Assert.Equal(new long[] { 4, 5, 2, 3, 1 }, CompetitionTexts.Sort(list).Select(c => c.Id).ToArray());
    }

    [Fact]
    public void The_subtitle_has_the_dates_the_place_and_the_sport_that_exist()
    {
        var c = new CompetitionInfo(1, "Open", " Zagreb ", new DateOnly(2027, 3, 20), new DateOnly(2027, 3, 21), null, null, null, 2, true, "RegistrationOpen");

        Assert.Equal("20.03.2027. – 21.03.2027. · Zagreb · Judo", CompetitionTexts.Subtitle(c, "Judo"));
        Assert.Equal("20.03.2027. – 21.03.2027. · Zagreb", CompetitionTexts.Subtitle(c, null));
        Assert.Equal("20.03.2027.", CompetitionTexts.Subtitle(Comp(1, "RegistrationOpen", new DateOnly(2027, 3, 20)), " "));
    }

    [Fact]
    public void The_sport_is_found_by_its_number()
    {
        var sports = new[] { new SportInfo(1, "Judo", true), new SportInfo(2, "Boks", false) };

        Assert.Equal("Boks", CompetitionTexts.SportName(2, sports));
        Assert.Null(CompetitionTexts.SportName(3, sports));
        Assert.Null(CompetitionTexts.SportName(null, sports));
    }

    [Fact]
    public void Publishing_says_who_is_told_and_that_it_cannot_be_taken_back()
    {
        var c = Comp(1, "RegistrationOpen", new DateOnly(2027, 3, 20), name: "Zagreb Open");

        var all = CompetitionTexts.PublishConfirm(c, null);
        var one = CompetitionTexts.PublishConfirm(c, "Judo");

        Assert.Contains("Zagreb Open", all);
        Assert.Contains("svi aktivni članovi", all);
        Assert.Contains("sporta Judo", one);
        Assert.Contains("ne može povući", one);
        Assert.Contains("ne može povući", all);
        Assert.Equal("Objavljeno: članovi ga vide.", CompetitionTexts.PublishText(true));
        Assert.Contains("samo osoblje", CompetitionTexts.PublishText(false));
    }

    [Fact]
    public void The_deadline_line_is_empty_without_a_deadline()
    {
        var withDeadline = new CompetitionInfo(1, "N", null, new DateOnly(2027, 3, 20), null, new DateOnly(2027, 3, 1), null, null, null, true, "RegistrationOpen");

        Assert.Equal("Rok prijave: 01.03.2027.", CompetitionTexts.DeadlineText(withDeadline));
        Assert.Equal("", CompetitionTexts.DeadlineText(Comp(1, "RegistrationOpen", new DateOnly(2027, 3, 20))));
    }

    [Fact]
    public void An_entry_line_shows_the_status_and_the_result_when_there_is_one()
    {
        Assert.Equal("Prijavljen/a", CompetitionTexts.EntryLine(new CompetitionEntryInfo(1, "Ana", "registered", null, null, null)));
        Assert.Equal("Prijavljen/a · -80 kg", CompetitionTexts.EntryLine(new CompetitionEntryInfo(1, "Ana", "registered", "-80 kg", null, null)));
        Assert.Equal("Nastupio/la · -80 kg · 2. mjesto · Finale", CompetitionTexts.EntryLine(new CompetitionEntryInfo(1, "Ana", "competed", "-80 kg", 2, "Finale")));
        Assert.Equal("Odustao/la", CompetitionTexts.EntryLine(new CompetitionEntryInfo(1, "Ana", "withdrawn", null, null, null)));
    }

    [Fact]
    public void Only_members_who_are_still_in_the_club_and_not_on_the_list_can_be_entered()
    {
        MemberSummary M(long id, string name, DateOnly? left = null) => new(id, name, null, new DateOnly(2024, 1, 1), left, null);
        var all = new[] { M(1, "Željko"), M(2, "Ana"), M(3, "Bruno", new DateOnly(2026, 1, 1)), M(4, "Marta") };
        var entries = new[] { new CompetitionEntryInfo(4, "Marta", "registered", null, null, null) };

        var names = CompetitionTexts.AvailableMembers(all, entries).Select(m => m.FullName).ToArray();

        Assert.Equal(new[] { "Ana", "Željko" }, names);
    }

    [Fact]
    public void A_result_can_be_recorded_from_the_first_day()
    {
        var start = new DateOnly(2027, 3, 20);

        Assert.False(CompetitionTexts.CanRecordResult(start, start.AddDays(-1)));
        Assert.True(CompetitionTexts.CanRecordResult(start, start));
        Assert.True(CompetitionTexts.CanRecordResult(start, start.AddDays(5)));
    }
}

public class CompetitionEntryFormTests
{
    private static readonly DateOnly Start = new(2027, 3, 20);
    private static readonly DateOnly During = new(2027, 3, 21);

    private static CompetitionEntryForm Form(string? status, string? category = null, string? placement = null, string? note = null) =>
        new(status, category, placement, note);

    [Fact]
    public void A_registered_entry_may_have_a_category_but_no_result()
    {
        Assert.True(CompetitionTexts.TryBuildEntry(Form("registered", " -80 kg "), Start, Start.AddDays(-10), out var request, out _));
        Assert.Equal("registered", request!.Status);
        Assert.Equal("-80 kg", request.Category);
        Assert.Null(request.Placement);
        Assert.Null(request.ResultNote);

        Assert.False(CompetitionTexts.TryBuildEntry(Form("registered", placement: "1"), Start, During, out _, out var e1));
        Assert.Contains("nastupio", e1);
        Assert.False(CompetitionTexts.TryBuildEntry(Form("withdrawn", note: "ozljeda"), Start, During, out _, out _));
        Assert.True(CompetitionTexts.TryBuildEntry(Form("withdrawn", note: "  "), Start, During, out _, out _));
    }

    [Fact]
    public void A_result_is_accepted_for_someone_who_competed_once_the_competition_began()
    {
        Assert.True(CompetitionTexts.TryBuildEntry(Form("competed", "-80 kg", " 2 ", " Finale "), Start, During, out var request, out _));
        Assert.Equal("competed", request!.Status);
        Assert.Equal(2, request.Placement!.Value);
        Assert.Equal("Finale", request.ResultNote);

        Assert.True(CompetitionTexts.TryBuildEntry(Form("competed"), Start, Start, out _, out _));
        Assert.False(CompetitionTexts.TryBuildEntry(Form("competed"), Start, Start.AddDays(-1), out _, out var early));
        Assert.Contains("još nije počelo", early);
    }

    [Fact]
    public void The_place_is_a_whole_number_from_1_to_999()
    {
        Assert.True(CompetitionTexts.TryBuildEntry(Form("competed", placement: "999"), Start, During, out _, out _));
        foreach (var bad in new[] { "0", "1000", "-1", "1.5", "dva", "+2", "1 2" })
        {
            Assert.False(CompetitionTexts.TryBuildEntry(Form("competed", placement: bad), Start, During, out var r, out var error));
            Assert.Null(r);
            Assert.Contains("Plasman", error);
        }
    }

    [Fact]
    public void The_status_must_be_one_of_the_three_and_the_texts_have_limits()
    {
        Assert.False(CompetitionTexts.TryBuildEntry(Form(null), Start, During, out _, out _));
        Assert.False(CompetitionTexts.TryBuildEntry(Form("winner"), Start, During, out _, out _));

        Assert.True(CompetitionTexts.TryBuildEntry(Form("registered", new string('a', 100)), Start, During, out _, out _));
        Assert.False(CompetitionTexts.TryBuildEntry(Form("registered", new string('a', 101)), Start, During, out _, out var e1));
        Assert.Contains("Kategorija", e1);
        Assert.True(CompetitionTexts.TryBuildEntry(Form("competed", note: new string('a', 500)), Start, During, out _, out _));
        Assert.False(CompetitionTexts.TryBuildEntry(Form("competed", note: new string('a', 501)), Start, During, out _, out var e2));
        Assert.Contains("Bilješka", e2);
    }

    [Fact]
    public void The_screen_offers_exactly_the_statuses_the_server_knows()
    {
        Assert.Equal(new[] { "registered", "withdrawn", "competed" }, CompetitionTexts.Statuses.ToArray());
        foreach (var status in CompetitionTexts.Statuses)
            Assert.True(CompetitionTexts.StatusLabel(status).Length > 0);
    }
}

public class StaffCompetitionsApiTests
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

    private const string CompetitionJson =
        "{\"id\":7,\"name\":\"Zagreb Open\",\"location\":\"Zagreb\",\"startsOn\":\"2027-03-20\",\"endsOn\":null,\"registrationDeadline\":null,\"description\":null,\"externalUrl\":null,\"sportId\":null,\"isPublished\":false,\"phase\":\"RegistrationOpen\"}";

    [Fact]
    public async Task The_list_asks_for_past_competitions_only_when_told_to()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK, "[" + CompetitionJson + "]"));

        var upcoming = await client.ListCompetitionsAsync();
        await client.ListCompetitionsAsync(includePast: true);

        Assert.Equal("/api/competitions?includePast=false", handler.Seen[0].Path);
        Assert.Equal("/api/competitions?includePast=true", handler.Seen[1].Path);
        Assert.Equal("Bearer tok", handler.Seen[0].Authorization);
        Assert.Equal("Zagreb Open", upcoming[0].Name);
        Assert.False(upcoming[0].IsPublished);
    }

    [Fact]
    public async Task Creating_and_changing_a_competition_send_the_whole_request()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK, CompetitionJson));
        var request = new CompetitionRequest("Zagreb Open", "Zagreb", new DateOnly(2027, 3, 20), null, null, null, "https://smoothcomp.com/e/1", 3);

        var created = await client.CreateCompetitionAsync(request);
        await client.UpdateCompetitionAsync(7, request);
        await client.GetCompetitionAsync(7);

        Assert.Equal(HttpMethod.Post, handler.Seen[0].Method);
        Assert.Equal("/api/competitions", handler.Seen[0].Path);
        Assert.Equal(HttpMethod.Put, handler.Seen[1].Method);
        Assert.Equal("/api/competitions/7", handler.Seen[1].Path);
        Assert.Equal("/api/competitions/7", handler.Seen[2].Path);
        Assert.Contains("\"name\":\"Zagreb Open\"", handler.Seen[0].Body);
        Assert.Contains("\"startsOn\":\"2027-03-20\"", handler.Seen[0].Body);
        Assert.Contains("\"externalUrl\":\"https://smoothcomp.com/e/1\"", handler.Seen[0].Body);
        Assert.Contains("\"sportId\":3", handler.Seen[1].Body);
        Assert.Equal(7L, created.Id);
    }

    [Fact]
    public async Task Publishing_posts_to_the_publish_address_without_a_body()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK, CompetitionJson.Replace("false", "true")));

        var published = await client.PublishCompetitionAsync(7);

        Assert.Equal(HttpMethod.Post, handler.Seen[0].Method);
        Assert.Equal("/api/competitions/7/publish", handler.Seen[0].Path);
        Assert.Null(handler.Seen[0].Body);
        Assert.True(published.IsPublished);
    }

    [Fact]
    public async Task Entries_are_listed_added_and_changed_per_member()
    {
        const string entry = "{\"memberId\":4,\"memberName\":\"Ana\",\"status\":\"registered\",\"category\":\"-80 kg\",\"placement\":null,\"resultNote\":null}";
        var (client, handler) = await MakeAsync(r => Json(
            HttpStatusCode.OK, r.Method == HttpMethod.Get ? "[" + entry + "]" : entry));

        var listed = await client.GetCompetitionEntriesAsync(7);
        await client.AddCompetitionEntryAsync(7, 4, "-80 kg");
        await client.UpdateCompetitionEntryAsync(7, 4, new UpdateCompetitionEntryRequest("competed", "-80 kg", 2, "Finale"));

        Assert.Equal("/api/competitions/7/entries", handler.Seen[0].Path);
        Assert.Equal(HttpMethod.Post, handler.Seen[1].Method);
        Assert.Equal("/api/competitions/7/entries", handler.Seen[1].Path);
        Assert.Contains("\"memberId\":4", handler.Seen[1].Body);
        Assert.Contains("\"category\":\"-80 kg\"", handler.Seen[1].Body);
        Assert.Equal(HttpMethod.Put, handler.Seen[2].Method);
        Assert.Equal("/api/competitions/7/entries/4", handler.Seen[2].Path);
        Assert.Contains("\"status\":\"competed\"", handler.Seen[2].Body);
        Assert.Contains("\"placement\":2", handler.Seen[2].Body);
        Assert.Equal("Ana", listed[0].MemberName);
        Assert.Equal("-80 kg", listed[0].Category);
    }

    [Fact]
    public async Task A_refusal_from_the_server_reaches_the_screen_as_an_error()
    {
        var (client, _) = await MakeAsync(_ => Json(HttpStatusCode.Conflict, "{\"title\":\"Član je već na popisu za ovo natjecanje.\",\"status\":409}"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.AddCompetitionEntryAsync(7, 4));

        Assert.Equal(HttpStatusCode.Conflict, ex.Status);
        Assert.Contains("već na popisu", ex.Message);
    }
}
