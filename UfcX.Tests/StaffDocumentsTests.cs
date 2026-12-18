using System.Net;
using System.Text;
using System.Text.Json;
using UfcX.Client;

namespace UfcX.Tests;

public class DocumentTextsTests
{
    private static readonly DateOnly D = new(2027, 3, 5);
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0];
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7 rest");

    [Fact]
    public void Each_medical_standing_has_its_text_and_tone()
    {
        Assert.Equal(new Display("Nema liječničkog pregleda", Tone.Bad), DocumentTexts.Medical("None", null, null));
        Assert.Equal(new Display("Pregled je istekao 05.03.2027.", Tone.Bad), DocumentTexts.Medical("Expired", D, -4));
        Assert.Equal(new Display("Pregled vrijedi do 05.03.2027. (još 10 dana)", Tone.Warning), DocumentTexts.Medical("ExpiringSoon", D, 10));
        Assert.Equal(new Display("Pregled vrijedi do 05.03.2027.", Tone.Good), DocumentTexts.Medical("Active", D, 200));
    }

    [Fact]
    public void An_unknown_standing_is_not_shown_as_good()
    {
        Assert.Equal(Tone.Neutral, DocumentTexts.Medical("Whatever", D, 5).Tone);
        Assert.Equal(Tone.Neutral, DocumentTexts.Medical("Active", null, null).Tone);
    }

    [Fact]
    public void Consent_text_names_who_has_to_sign()
    {
        Assert.Equal(new Display("Suglasnost člana potpisana 05.03.2027.", Tone.Good), DocumentTexts.Consent("member", true, D));
        Assert.Equal(new Display("Suglasnost skrbnika potpisana 05.03.2027.", Tone.Good), DocumentTexts.Consent("guardian", true, D));
        Assert.Equal(new Display("Suglasnost člana nedostaje", Tone.Bad), DocumentTexts.Consent("member", false, null));
        Assert.Equal(new Display("Suglasnost skrbnika nedostaje", Tone.Bad), DocumentTexts.Consent("guardian", false, null));
    }

    [Fact]
    public void A_present_consent_without_a_date_still_counts_as_missing_in_the_text()
    {
        Assert.Equal(Tone.Bad, DocumentTexts.Consent("member", true, null).Tone);
    }

    [Fact]
    public void Kinds_have_readable_names()
    {
        Assert.Equal("Liječnički pregled", DocumentTexts.KindLabel("medical_exam"));
        Assert.Equal("Suglasnost člana", DocumentTexts.KindLabel("member_consent"));
        Assert.Equal("Suglasnost skrbnika", DocumentTexts.KindLabel("guardian_consent"));
        Assert.Equal("Dokument", DocumentTexts.KindLabel("something_new"));
    }

    [Fact]
    public void Sizes_are_shown_in_the_unit_that_fits()
    {
        Assert.Equal("512 B", DocumentTexts.SizeText(512));
        Assert.Equal("340 KB", DocumentTexts.SizeText(340 * 1024));
        Assert.Equal("1,5 MB", DocumentTexts.SizeText(1_572_864));
        Assert.Equal("1023 KB", DocumentTexts.SizeText(1023 * 1024));
        Assert.Equal("1 KB", DocumentTexts.SizeText(1024));
        Assert.Equal("1,0 MB", DocumentTexts.SizeText(1024 * 1024));
    }

    [Fact]
    public void A_document_line_uses_the_given_time_zone_for_the_date()
    {
        var uploaded = new DateTimeOffset(2027, 3, 4, 23, 30, 0, TimeSpan.Zero);   // already the 5th in Zagreb
        var info = new DocumentInfo(1, "medical_exam", "application/pdf", 340 * 1024, uploaded);
        var zagreb = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test");

        Assert.Equal("Liječnički pregled · 340 KB · 05.03.2027.", DocumentTexts.DocumentLine(info, zagreb));
        Assert.Equal("Liječnički pregled · 340 KB · 04.03.2027.", DocumentTexts.DocumentLine(info, TimeZoneInfo.Utc));
    }

    [Fact]
    public void The_date_is_sent_in_the_iso_form_whatever_the_language()
    {
        Assert.Equal("2027-03-05", DocumentTexts.IsoDate(D));
    }

    [Fact]
    public void The_file_type_is_read_from_the_bytes_not_from_the_name()
    {
        Assert.Equal("image/jpeg", DocumentTexts.CheckFile(new PickedFile("scan.pdf", Jpeg)).ContentType);
        Assert.Equal("application/pdf", DocumentTexts.CheckFile(new PickedFile("scan.jpg", Pdf)).ContentType);
        Assert.Equal("image/png", DocumentTexts.CheckFile(new PickedFile("a", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0])).ContentType);
        Assert.Equal("image/webp", DocumentTexts.CheckFile(new PickedFile("a", Encoding.ASCII.GetBytes("RIFF....WEBPVP8 "))).ContentType);
        Assert.Equal("image/heic", DocumentTexts.CheckFile(new PickedFile("a", [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'h', (byte)'e', (byte)'i', (byte)'c'])).ContentType);
    }

    [Fact]
    public void Empty_big_and_unknown_files_are_refused_with_a_reason()
    {
        Assert.Equal("Datoteka je prazna.", DocumentTexts.CheckFile(new PickedFile("a.pdf", [])).Error);
        Assert.Equal("Datoteka je veća od 20 MB.", DocumentTexts.CheckFile(new PickedFile("a.pdf", new byte[DocumentTexts.MaxSizeBytes + 1])).Error);
        Assert.Equal("Dopušteni su JPEG, PNG, WebP, HEIC/HEIF i PDF.", DocumentTexts.CheckFile(new PickedFile("a.pdf", Encoding.ASCII.GetBytes("plain text"))).Error);
    }

    [Fact]
    public void A_file_of_exactly_the_limit_is_accepted()
    {
        var content = new byte[DocumentTexts.MaxSizeBytes];
        Jpeg.CopyTo(content, 0);
        Assert.Null(DocumentTexts.CheckFile(new PickedFile("a.jpg", content)).Error);
    }

    [Fact]
    public void A_guardian_has_to_give_a_name_but_a_member_does_not()
    {
        Assert.Equal("Upiši ime osobe koja je potpisala.", DocumentTexts.ConsentNameError("guardian", ""));
        Assert.Equal("Upiši ime osobe koja je potpisala.", DocumentTexts.ConsentNameError("guardian", "   "));
        Assert.Null(DocumentTexts.ConsentNameError("guardian", "Ana Horvat"));
        Assert.Null(DocumentTexts.ConsentNameError("member", null));
    }

    [Fact]
    public void Only_an_admin_opens_scans()
    {
        Assert.True(DocumentTexts.CanOpenScans(true));
        Assert.False(DocumentTexts.CanOpenScans(false));
    }
}

public class StaffDocumentsApiTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Authorization, string? ContentType, string? Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Seen.Add((request.Method, request.RequestUri!.PathAndQuery, request.Headers.Authorization?.ToString(),
                request.Content?.Headers.ContentType?.MediaType, body));
            return respond(request);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static async Task<(ApiClient Client, Handler Handler)> SignedInAsync(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var tokens = new InMemoryTokenStore();
        await tokens.SaveAsync(new Session("tok", DateTimeOffset.UtcNow.AddHours(1)));
        var handler = new Handler(respond);
        return (new ApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") }, tokens), handler);
    }

    private static readonly PickedFile Scan = new("pregled 2027.jpg", [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4]);

    [Fact]
    public async Task The_status_is_read_with_its_documents()
    {
        var (client, handler) = await SignedInAsync(_ => Json(HttpStatusCode.OK,
            "{\"memberId\":7,\"medicalStanding\":\"Active\",\"medicalValidUntil\":\"2027-03-05\",\"medicalDaysLeft\":200," +
            "\"consentRequiredKind\":\"guardian\",\"consentPresent\":false,\"consentSignedOn\":null," +
            "\"documents\":[{\"id\":3,\"kind\":\"medical_exam\",\"contentType\":\"image/jpeg\",\"sizeBytes\":2048,\"uploadedAt\":\"2026-12-01T10:00:00+00:00\"}]}"));

        var status = await client.GetDocumentsAsync(7);

        Assert.Equal("/api/members/7/documents", handler.Seen[0].Path);
        Assert.Equal("Active", status.MedicalStanding);
        Assert.Equal(new DateOnly(2027, 3, 5), status.MedicalValidUntil);
        Assert.False(status.ConsentPresent);
        Assert.Equal(1, status.Documents.Count);
        Assert.Equal("medical_exam", status.Documents[0].Kind);
    }

    [Fact]
    public async Task A_medical_exam_is_sent_as_a_form_with_the_date_and_the_file()
    {
        var (client, handler) = await SignedInAsync(_ => Json(HttpStatusCode.Created,
            "{\"id\":5,\"performedOn\":\"2026-12-01\",\"validUntil\":\"2027-12-01\",\"documentId\":9}"));

        var result = await client.UploadMedicalExamAsync(7, new DateOnly(2026, 12, 1), Scan);

        var seen = handler.Seen[0];
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal("/api/members/7/medical-exams", seen.Path);
        Assert.Equal("Bearer tok", seen.Authorization);
        Assert.Equal("multipart/form-data", seen.ContentType);
        Assert.Contains("name=performedOn", seen.Body);
        Assert.Contains("2026-12-01", seen.Body);
        Assert.Contains("name=file", seen.Body);
        Assert.Contains("Content-Type: image/jpeg", seen.Body);
        Assert.Equal(9L, result.DocumentId);
        Assert.Equal(new DateOnly(2027, 12, 1), result.ValidUntil);
    }

    [Fact]
    public async Task A_consent_is_sent_with_kind_date_and_signer()
    {
        var (client, handler) = await SignedInAsync(_ => Json(HttpStatusCode.Created, "{\"documentId\":11,\"kind\":\"guardian_consent\"}"));

        var result = await client.UploadConsentAsync(7, "guardian", new DateOnly(2026, 12, 2), "  Ana Horvat ", Scan);

        var seen = handler.Seen[0];
        Assert.Equal("/api/members/7/consents", seen.Path);
        Assert.Contains("name=kind", seen.Body);
        Assert.Contains("guardian", seen.Body);
        Assert.Contains("name=signedOn", seen.Body);
        Assert.Contains("2026-12-02", seen.Body);
        Assert.Contains("name=signedByName", seen.Body);
        Assert.Contains("Ana Horvat", seen.Body);
        Assert.False(seen.Body!.Contains("  Ana Horvat "));
        Assert.Equal("guardian_consent", result.Kind);
    }

    [Fact]
    public async Task A_wrong_file_is_refused_before_anything_is_sent()
    {
        var (client, handler) = await SignedInAsync(_ => Json(HttpStatusCode.Created, "{}"));
        var text = new PickedFile("notes.pdf", Encoding.ASCII.GetBytes("not a pdf"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.UploadMedicalExamAsync(7, new DateOnly(2026, 12, 1), text));
        var ex2 = await Assert.ThrowsAsync<ApiException>(() => client.UploadConsentAsync(7, "member", new DateOnly(2026, 12, 1), null, text));

        Assert.Equal("Dopušteni su JPEG, PNG, WebP, HEIC/HEIF i PDF.", ex.Message);
        Assert.Equal("Dopušteni su JPEG, PNG, WebP, HEIC/HEIF i PDF.", ex2.Message);
        Assert.Equal(0, handler.Seen.Count);
    }

    [Fact]
    public async Task The_servers_refusal_of_an_upload_is_shown_as_it_is()
    {
        var (client, _) = await SignedInAsync(_ => Json(HttpStatusCode.Conflict, "{\"title\":\"Za taj datum već postoji pregled.\"}"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.UploadMedicalExamAsync(7, new DateOnly(2026, 12, 1), Scan));

        Assert.Equal("Za taj datum već postoji pregled.", ex.Message);
    }

    [Fact]
    public async Task A_scan_is_downloaded_with_its_name_and_type()
    {
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        var (client, handler) = await SignedInAsync(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
            response.Content.Headers.ContentDisposition = new System.Net.Http.Headers.ContentDispositionHeaderValue("attachment") { FileName = "\"pregled.pdf\"" };
            return response;
        });

        var file = await client.DownloadDocumentAsync(9);

        Assert.Equal("/api/documents/9/file", handler.Seen[0].Path);
        Assert.Equal("Bearer tok", handler.Seen[0].Authorization);
        Assert.Equal("pregled.pdf", file.FileName);
        Assert.Equal("application/pdf", file.ContentType);
        Assert.Equal(bytes, file.Content);
    }

    [Fact]
    public async Task A_download_without_a_name_gets_a_neutral_one()
    {
        var (client, _) = await SignedInAsync(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) });

        var file = await client.DownloadDocumentAsync(9);

        Assert.Equal("dokument", file.FileName);
        Assert.Equal("application/octet-stream", file.ContentType);
    }

    [Fact]
    public async Task A_scan_that_is_not_there_says_so()
    {
        var (client, _) = await SignedInAsync(_ => Json(HttpStatusCode.NotFound, "{}"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.DownloadDocumentAsync(9));

        Assert.Equal(HttpStatusCode.NotFound, ex.Status);
    }
}
