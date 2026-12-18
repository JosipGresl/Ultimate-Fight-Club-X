using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Documents;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

[Collection(ApiCollection.Name)]
public class DocumentTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>The first bytes of a real JPEG, then filler. Enough for the server's content check.</summary>
    private static byte[] Jpeg(int size = 2048)
    {
        var bytes = new byte[size];
        new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01 }.CopyTo(bytes, 0);
        Random.Shared.NextBytes(bytes.AsSpan(12));
        return bytes;
    }

    private async Task<HttpClient> SignInAsync(string email, string password = Password)
    {
        var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private Task<HttpClient> AdminAsync() => SignInAsync(ApiFixture.AdminEmail, ApiFixture.AdminPassword);

    private static MultipartFormDataContent ExamForm(byte[] bytes, DateOnly performedOn,
        string contentType = "image/jpeg", string fileName = "scan.jpg")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        form.Add(new StringContent(performedOn.ToString("yyyy-MM-dd")), "performedOn");
        return form;
    }

    private static MultipartFormDataContent ConsentForm(byte[] bytes, string kind, string? signedBy)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "file", "consent.jpg");
        form.Add(new StringContent(kind), "kind");
        form.Add(new StringContent(Today.ToString("yyyy-MM-dd")), "signedOn");
        if (signedBy is not null) form.Add(new StringContent(signedBy), "signedByName");
        return form;
    }

    private Task<long> NewMemberAsync(DateOnly? dateOfBirth = null) =>
        fixture.AddMemberAsync($"Member {Guid.NewGuid():N}", dateOfBirth ?? new DateOnly(1995, 5, 5));

    /// <summary>A trainer who trains a group that contains the given member.</summary>
    private async Task<HttpClient> TrainerOfAsync(long memberId)
    {
        var email = NewEmail();
        var userId = await fixture.AddUserAsync(email, Password, ClubRoles.Trainer);
        await fixture.WithDbAsync(async db =>
        {
            var sport = new Sport { ClubId = fixture.ClubId, Name = $"Sport {Guid.NewGuid():N}" };
            db.Sports.Add(sport);
            await db.SaveChangesAsync();
            var group = new TrainingGroup { ClubId = fixture.ClubId, SportId = sport.Id, Name = $"Group {Guid.NewGuid():N}" };
            db.TrainingGroups.Add(group);
            await db.SaveChangesAsync();
            db.GroupTrainers.Add(new GroupTrainer { ClubId = fixture.ClubId, GroupId = group.Id, UserId = userId });
            db.GroupMemberships.Add(new GroupMembership { ClubId = fixture.ClubId, GroupId = group.Id, MemberId = memberId, JoinedOn = Today.AddMonths(-1) });
            await db.SaveChangesAsync();
        });
        return await SignInAsync(email);
    }

    private async Task<HttpClient> AccountOfMemberAsync(long memberId)
    {
        var email = NewEmail();
        var userId = await fixture.AddUserAsync(email, Password, ClubRoles.Member);
        await fixture.WithDbAsync(async db =>
        {
            db.MemberUserLinks.Add(new MemberUserLink { ClubId = fixture.ClubId, MemberId = memberId, UserId = userId, AccessAs = ClubRoles.Member });
            await db.SaveChangesAsync();
        });
        return await SignInAsync(email);
    }

    private static async Task<MedicalExamInfo> UploadExamAsync(HttpClient client, long memberId, byte[] bytes, DateOnly? performedOn = null)
    {
        var response = await client.PostAsync($"/api/members/{memberId}/medical-exams", ExamForm(bytes, performedOn ?? Today));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MedicalExamInfo>())!;
    }

    // ----- uploading a medical exam ----------------------------------------------------------

    [Fact]
    public async Task Documents_need_a_token()
    {
        var response = await fixture.CreateClient().GetAsync("/api/members/1/documents");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_trainer_uploads_an_exam_and_everyone_sees_when_it_expires_but_the_trainer_cannot_open_the_scan()
    {
        var memberId = await NewMemberAsync();
        var trainer = await TrainerOfAsync(memberId);

        var exam = await UploadExamAsync(trainer, memberId, Jpeg(), Today);
        var status = await trainer.GetFromJsonAsync<MemberDocumentStatus>($"/api/members/{memberId}/documents");

        Assert.Equal(Today.AddMonths(12), exam.ValidUntil);
        Assert.Equal("Active", status!.MedicalStanding);
        Assert.Equal(exam.ValidUntil, status.MedicalValidUntil);
        Assert.Empty(status.Documents);   // the trainer sees the status, not the scans
        Assert.Equal(HttpStatusCode.NotFound, (await trainer.GetAsync($"/api/documents/{exam.DocumentId}/file")).StatusCode);
    }

    [Fact]
    public async Task An_admin_opens_the_scan_and_both_the_upload_and_the_viewing_are_written_to_the_audit_log()
    {
        var memberId = await NewMemberAsync();
        var admin = await AdminAsync();
        var bytes = Jpeg();
        var exam = await UploadExamAsync(admin, memberId, bytes);

        var response = await admin.GetAsync($"/api/documents/{exam.DocumentId}/file");
        var downloaded = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(bytes, downloaded);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString());

        var actions = await fixture.WithDbAsync(db => db.AuditLog
            .Where(a => a.EntityType == "document" && a.EntityId == exam.DocumentId)
            .Select(a => a.Action).ToListAsync());
        Assert.Contains("document.upload", actions);
        Assert.Contains("document.view", actions);
    }

    [Fact]
    public async Task A_scan_whose_file_is_missing_or_whose_key_is_not_one_the_server_made_is_not_found()
    {
        var memberId = await NewMemberAsync();
        var admin = await AdminAsync();
        var missing = await UploadExamAsync(admin, memberId, Jpeg());
        var demo = await UploadExamAsync(admin, memberId, Jpeg(), Today.AddDays(-1));

        await fixture.WithDbAsync(async db =>
        {
            await db.Set<Document>().Where(d => d.Id == missing.DocumentId)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.StorageKey, $"{fixture.ClubId}/{memberId}/{new string('a', 32)}"));
            await db.Set<Document>().Where(d => d.Id == demo.DocumentId)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.StorageKey, $"demo/club-1/member-{memberId}/medical.jpg"));
        });

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/documents/{missing.DocumentId}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/documents/{demo.DocumentId}/file")).StatusCode);
    }

    [Fact]
    public async Task A_member_opens_their_own_scan_but_not_someone_elses()
    {
        var own = await NewMemberAsync();
        var other = await NewMemberAsync();
        var admin = await AdminAsync();
        var ownExam = await UploadExamAsync(admin, own, Jpeg());
        var otherExam = await UploadExamAsync(admin, other, Jpeg());
        var client = await AccountOfMemberAsync(own);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/documents/{ownExam.DocumentId}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/documents/{otherExam.DocumentId}/file")).StatusCode);

        var status = await client.GetFromJsonAsync<MemberDocumentStatus>($"/api/members/{own}/documents");
        Assert.Single(status!.Documents);
    }

    [Fact]
    public async Task A_member_cannot_upload()
    {
        var memberId = await NewMemberAsync();
        var client = await AccountOfMemberAsync(memberId);

        var response = await client.PostAsync($"/api/members/{memberId}/medical-exams", ExamForm(Jpeg(), Today));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_trainer_cannot_upload_for_a_member_outside_their_groups()
    {
        var mine = await NewMemberAsync();
        var someoneElses = await NewMemberAsync();
        var trainer = await TrainerOfAsync(mine);

        var response = await trainer.PostAsync($"/api/members/{someoneElses}/medical-exams", ExamForm(Jpeg(), Today));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ----- the file is checked ---------------------------------------------------------------

    [Fact]
    public async Task A_script_renamed_to_jpg_is_refused()
    {
        var memberId = await NewMemberAsync();
        var admin = await AdminAsync();
        var script = System.Text.Encoding.UTF8.GetBytes("<script>alert(1)</script>");

        var response = await admin.PostAsync($"/api/members/{memberId}/medical-exams", ExamForm(script, Today));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_file_whose_declared_type_does_not_match_its_content_is_refused()
    {
        var memberId = await NewMemberAsync();
        var admin = await AdminAsync();

        var response = await admin.PostAsync($"/api/members/{memberId}/medical-exams", ExamForm(Jpeg(), Today, contentType: "image/png"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_file_over_20_MB_is_refused()
    {
        var memberId = await NewMemberAsync();
        var admin = await AdminAsync();

        var response = await admin.PostAsync($"/api/members/{memberId}/medical-exams", ExamForm(Jpeg(21 * 1024 * 1024), Today));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_exam_in_the_future_is_refused_and_the_same_date_twice_is_a_conflict()
    {
        var memberId = await NewMemberAsync();
        var admin = await AdminAsync();

        var future = await admin.PostAsync($"/api/members/{memberId}/medical-exams", ExamForm(Jpeg(), Today.AddDays(1)));
        await UploadExamAsync(admin, memberId, Jpeg(), Today);
        var again = await admin.PostAsync($"/api/members/{memberId}/medical-exams", ExamForm(Jpeg(), Today));

        Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    // ----- standing ---------------------------------------------------------------------------

    [Fact]
    public async Task An_exam_that_ends_soon_is_expiring_and_an_old_one_is_expired_and_none_is_none()
    {
        var admin = await AdminAsync();
        var none = await NewMemberAsync();
        var soon = await NewMemberAsync();
        var old = await NewMemberAsync();
        await UploadExamAsync(admin, soon, Jpeg(), Today.AddMonths(-12).AddDays(10));   // ends in 10 days
        await UploadExamAsync(admin, old, Jpeg(), Today.AddMonths(-14));

        string Standing(MemberDocumentStatus s) => s.MedicalStanding;
        Assert.Equal("None", Standing((await admin.GetFromJsonAsync<MemberDocumentStatus>($"/api/members/{none}/documents"))!));
        Assert.Equal("ExpiringSoon", Standing((await admin.GetFromJsonAsync<MemberDocumentStatus>($"/api/members/{soon}/documents"))!));
        Assert.Equal("Expired", Standing((await admin.GetFromJsonAsync<MemberDocumentStatus>($"/api/members/{old}/documents"))!));
    }

    // ----- consents ---------------------------------------------------------------------------

    [Fact]
    public async Task An_adult_gives_their_own_consent_and_a_guardian_consent_is_refused_for_an_adult()
    {
        var memberId = await NewMemberAsync();
        var admin = await AdminAsync();

        var wrong = await admin.PostAsync($"/api/members/{memberId}/consents", ConsentForm(Jpeg(), "guardian", "Someone"));
        var before = await admin.GetFromJsonAsync<MemberDocumentStatus>($"/api/members/{memberId}/documents");
        var right = await admin.PostAsync($"/api/members/{memberId}/consents", ConsentForm(Jpeg(), "member", null));
        var after = await admin.GetFromJsonAsync<MemberDocumentStatus>($"/api/members/{memberId}/documents");

        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal("member", before!.ConsentRequiredKind);
        Assert.False(before.ConsentPresent);
        Assert.Equal(HttpStatusCode.Created, right.StatusCode);
        Assert.True(after!.ConsentPresent);
    }

    [Fact]
    public async Task A_minor_needs_a_guardian_consent_with_the_signers_name()
    {
        var memberId = await NewMemberAsync(Today.AddYears(-10));
        var admin = await AdminAsync();

        var ownConsent = await admin.PostAsync($"/api/members/{memberId}/consents", ConsentForm(Jpeg(), "member", null));
        var noName = await admin.PostAsync($"/api/members/{memberId}/consents", ConsentForm(Jpeg(), "guardian", null));
        var ok = await admin.PostAsync($"/api/members/{memberId}/consents", ConsentForm(Jpeg(), "guardian", "Parent Name"));
        var status = await admin.GetFromJsonAsync<MemberDocumentStatus>($"/api/members/{memberId}/documents");

        Assert.Equal(HttpStatusCode.BadRequest, ownConsent.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noName.StatusCode);
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal("guardian", status!.ConsentRequiredKind);
        Assert.True(status.ConsentPresent);
    }

    // ----- clubs are separate -------------------------------------------------------------------

    [Fact]
    public async Task An_admin_of_another_club_cannot_open_or_upload()
    {
        var memberId = await NewMemberAsync();
        var admin = await AdminAsync();
        var exam = await UploadExamAsync(admin, memberId, Jpeg());
        var otherClubId = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Other {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            return club.Id;
        });
        var email = NewEmail();
        await fixture.AddUserInClubAsync(email, Password, ClubRoles.Admin, otherClubId);
        var otherAdmin = await SignInAsync(email);

        Assert.Equal(HttpStatusCode.NotFound, (await otherAdmin.GetAsync($"/api/documents/{exam.DocumentId}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAdmin.GetAsync($"/api/members/{memberId}/documents")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAdmin.PostAsync($"/api/members/{memberId}/medical-exams", ExamForm(Jpeg(), Today))).StatusCode);
    }
}
