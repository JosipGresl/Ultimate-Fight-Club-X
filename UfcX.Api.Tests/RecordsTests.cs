using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UfcX.Api.Audit;
using UfcX.Api.Auth;
using UfcX.Api.Documents;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>Taking scans and consents back, and reading the audit log.</summary>
[Collection(ApiCollection.Name)]
public class RecordsTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static byte[] Jpeg()
    {
        var bytes = new byte[2048];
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

    private async Task<HttpClient> UserWithRoleAsync(string role)
    {
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, role);
        return await SignInAsync(email);
    }

    private Task<long> NewMemberAsync() => fixture.AddMemberAsync($"Member {Guid.NewGuid():N}", new DateOnly(1995, 5, 5));

    private static MultipartFormDataContent ExamForm(DateOnly performedOn)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Jpeg());
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "file", "scan.jpg");
        form.Add(new StringContent(performedOn.ToString("yyyy-MM-dd")), "performedOn");
        return form;
    }

    private static MultipartFormDataContent ConsentForm()
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Jpeg());
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "file", "consent.jpg");
        form.Add(new StringContent("member"), "kind");
        form.Add(new StringContent(Today.ToString("yyyy-MM-dd")), "signedOn");
        return form;
    }

    private static async Task<MedicalExamInfo> UploadExamAsync(HttpClient client, long memberId, DateOnly performedOn)
    {
        var response = await client.PostAsync($"/api/members/{memberId}/medical-exams", ExamForm(performedOn));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MedicalExamInfo>())!;
    }

    private static async Task<UploadedDocument> UploadConsentAsync(HttpClient client, long memberId)
    {
        var response = await client.PostAsync($"/api/members/{memberId}/consents", ConsentForm());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<UploadedDocument>())!;
    }

    private static async Task<MemberDocumentStatus> StatusAsync(HttpClient client, long memberId) =>
        (await client.GetFromJsonAsync<MemberDocumentStatus>($"/api/members/{memberId}/documents"))!;

    private Task<int> AuditCountAsync(string action, long entityId) => fixture.WithDbAsync(async db =>
        await db.AuditLog.CountAsync(a => a.Action == action && a.EntityId == entityId));

    private async Task<bool> FileExistsAsync(long documentId)
    {
        var key = await fixture.WithDbAsync(async db =>
            await db.Set<Document>().Where(d => d.Id == documentId).Select(d => d.StorageKey).SingleAsync());
        using var scope = fixture.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IFileStore>();
        await using var stream = await store.OpenReadAsync(key, CancellationToken.None);
        return stream is not null;
    }

    private Task<bool> IsMarkedDeletedAsync(long documentId) => fixture.WithDbAsync(async db =>
        await db.Set<Document>().AnyAsync(d => d.Id == documentId && d.DeletedAt != null));

    // ----- deleting a scan ------------------------------------------------------------------

    [Fact]
    public async Task Deleting_an_exam_scan_removes_the_exam_and_the_file_and_leaves_the_other_exam()
    {
        var admin = await AdminAsync();
        var memberId = await NewMemberAsync();
        var older = await UploadExamAsync(admin, memberId, Today.AddDays(-60));
        var newer = await UploadExamAsync(admin, memberId, Today);
        Assert.True(await FileExistsAsync(newer.DocumentId));

        var response = await admin.DeleteAsync($"/api/documents/{newer.DocumentId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(await IsMarkedDeletedAsync(newer.DocumentId));
        Assert.False(await FileExistsAsync(newer.DocumentId));
        var status = await StatusAsync(admin, memberId);
        Assert.Equal(older.ValidUntil, status.MedicalValidUntil);
        Assert.Equal(older.DocumentId, status.Documents.Single().Id);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/documents/{newer.DocumentId}/file")).StatusCode);
        Assert.Equal(1, await AuditCountAsync("document.delete", newer.DocumentId));
    }

    [Fact]
    public async Task After_deleting_the_only_exam_the_member_has_none_and_the_right_scan_can_be_uploaded_for_the_same_date()
    {
        var admin = await AdminAsync();
        var memberId = await NewMemberAsync();
        var wrong = await UploadExamAsync(admin, memberId, Today);

        await admin.DeleteAsync($"/api/documents/{wrong.DocumentId}");

        var status = await StatusAsync(admin, memberId);
        Assert.Equal("None", status.MedicalStanding);
        Assert.Null(status.MedicalValidUntil);
        var again = await UploadExamAsync(admin, memberId, Today);
        Assert.Equal("Active", (await StatusAsync(admin, memberId)).MedicalStanding);
        Assert.False(again.DocumentId == wrong.DocumentId);
    }

    [Fact]
    public async Task Deleting_a_consent_scan_ends_the_consent()
    {
        var admin = await AdminAsync();
        var memberId = await NewMemberAsync();
        var consent = await UploadConsentAsync(admin, memberId);
        Assert.True((await StatusAsync(admin, memberId)).ConsentPresent);

        var response = await admin.DeleteAsync($"/api/documents/{consent.DocumentId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var status = await StatusAsync(admin, memberId);
        Assert.False(status.ConsentPresent);
        Assert.Equal(0, status.Documents.Count);
        Assert.False(await FileExistsAsync(consent.DocumentId));
    }

    [Fact]
    public async Task A_scan_can_only_be_deleted_once_and_only_by_an_admin()
    {
        var admin = await AdminAsync();
        var trainer = await UserWithRoleAsync(ClubRoles.Trainer);
        var member = await UserWithRoleAsync(ClubRoles.Member);
        var memberId = await NewMemberAsync();
        var exam = await UploadExamAsync(admin, memberId, Today);

        Assert.Equal(HttpStatusCode.Forbidden, (await trainer.DeleteAsync($"/api/documents/{exam.DocumentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.DeleteAsync($"/api/documents/{exam.DocumentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().DeleteAsync($"/api/documents/{exam.DocumentId}")).StatusCode);
        Assert.False(await IsMarkedDeletedAsync(exam.DocumentId));
        Assert.True(await FileExistsAsync(exam.DocumentId));

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/documents/{exam.DocumentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/documents/{exam.DocumentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync("/api/documents/999999999")).StatusCode);
    }

    [Fact]
    public async Task A_scan_of_another_club_cannot_be_deleted()
    {
        var admin = await AdminAsync();
        var foreignDocumentId = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            var member = new Member { ClubId = club.Id, FullName = "Stranger", DateOfBirth = new DateOnly(1990, 1, 1), JoinedOn = Today.AddYears(-1), CreatedAt = DateTimeOffset.UtcNow };
            db.Members.Add(member);
            await db.SaveChangesAsync();
            var document = new Document
            {
                ClubId = club.Id, MemberId = member.Id, Kind = DocumentKinds.MedicalExam, StorageKey = $"{club.Id}/{member.Id}/{Guid.NewGuid():N}",
                ContentType = "image/jpeg", SizeBytes = 100, UploadedByUserId = ApiFixtureAdminId(), UploadedAt = DateTimeOffset.UtcNow
            };
            db.Set<Document>().Add(document);
            await db.SaveChangesAsync();
            return document.Id;
        });

        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/documents/{foreignDocumentId}")).StatusCode);
        Assert.False(await IsMarkedDeletedAsync(foreignDocumentId));
    }

    private long ApiFixtureAdminId() => fixture.AdminUserId;

    // ----- withdrawing consent --------------------------------------------------------------

    [Fact]
    public async Task Withdrawing_consent_ends_it_keeps_the_scans_and_a_new_one_can_be_recorded()
    {
        var admin = await AdminAsync();
        var memberId = await NewMemberAsync();
        var consent = await UploadConsentAsync(admin, memberId);

        var response = await admin.PostAsync($"/api/members/{memberId}/consents/revoke", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var status = await StatusAsync(admin, memberId);
        Assert.False(status.ConsentPresent);
        Assert.Equal(consent.DocumentId, status.Documents.Single().Id);
        Assert.True(await FileExistsAsync(consent.DocumentId));
        Assert.Equal(1, await AuditCountAsync("consent.revoke", memberId));

        await UploadConsentAsync(admin, memberId);
        Assert.True((await StatusAsync(admin, memberId)).ConsentPresent);
    }

    [Fact]
    public async Task Withdrawing_a_consent_that_is_not_there_or_twice_is_a_conflict()
    {
        var admin = await AdminAsync();
        var memberId = await NewMemberAsync();

        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/members/{memberId}/consents/revoke", null)).StatusCode);

        await UploadConsentAsync(admin, memberId);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/members/{memberId}/consents/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/members/{memberId}/consents/revoke", null)).StatusCode);
    }

    [Fact]
    public async Task Only_an_admin_withdraws_consent_and_only_of_a_member_that_exists()
    {
        var admin = await AdminAsync();
        var trainer = await UserWithRoleAsync(ClubRoles.Trainer);
        var member = await UserWithRoleAsync(ClubRoles.Member);
        var memberId = await NewMemberAsync();
        await UploadConsentAsync(admin, memberId);

        Assert.Equal(HttpStatusCode.Forbidden, (await trainer.PostAsync($"/api/members/{memberId}/consents/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync($"/api/members/{memberId}/consents/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync("/api/members/999999999/consents/revoke", null)).StatusCode);
        Assert.True((await StatusAsync(admin, memberId)).ConsentPresent);
    }

    // ----- the audit log --------------------------------------------------------------------

    [Fact]
    public async Task The_audit_log_shows_what_an_admin_did_with_the_name_newest_first()
    {
        var admin = await AdminAsync();
        var memberId = await NewMemberAsync();
        var exam = await UploadExamAsync(admin, memberId, Today);
        await admin.DeleteAsync($"/api/documents/{exam.DocumentId}");

        var entries = (await admin.GetFromJsonAsync<List<AuditEntryInfo>>("/api/audit-log?limit=10"))!;

        var deleted = entries.First(e => e.Action == "document.delete" && e.EntityId == exam.DocumentId);
        var uploaded = entries.First(e => e.Action == "document.upload" && e.EntityId == exam.DocumentId);
        Assert.Equal("document", deleted.EntityType);
        Assert.Equal(ApiFixture.AdminEmail, deleted.UserName);   // the display name of a test account is its e-mail
        Assert.True(deleted.Id > uploaded.Id);
        Assert.True(entries.Select(e => e.Id).SequenceEqual(entries.Select(e => e.Id).OrderByDescending(id => id)));
    }

    [Fact]
    public async Task The_audit_log_is_read_in_pages_without_repeats_and_can_be_narrowed_to_one_action()
    {
        var admin = await AdminAsync();
        var memberId = await NewMemberAsync();
        for (var i = 0; i < 3; i++) await UploadExamAsync(admin, memberId, Today.AddDays(-i * 40));

        var first = (await admin.GetFromJsonAsync<List<AuditEntryInfo>>("/api/audit-log?limit=2&action=document.upload"))!;
        var second = (await admin.GetFromJsonAsync<List<AuditEntryInfo>>(
            $"/api/audit-log?limit=2&action=document.upload&beforeId={first.Last().Id}"))!;

        Assert.Equal(2, first.Count);
        Assert.True(second.Count >= 1);
        Assert.True(first.All(e => e.Action == "document.upload") && second.All(e => e.Action == "document.upload"));
        Assert.True(second.All(e => e.Id < first.Last().Id));
        Assert.False(first.Select(e => e.Id).Intersect(second.Select(e => e.Id)).Any());
    }

    [Fact]
    public async Task The_limit_is_kept_between_1_and_100()
    {
        var admin = await AdminAsync();
        var memberId = await NewMemberAsync();
        await UploadExamAsync(admin, memberId, Today);

        var tiny = (await admin.GetFromJsonAsync<List<AuditEntryInfo>>("/api/audit-log?limit=0"))!;
        var huge = (await admin.GetFromJsonAsync<List<AuditEntryInfo>>("/api/audit-log?limit=100000"))!;

        Assert.Equal(1, tiny.Count);
        Assert.True(huge.Count is >= 1 and <= 100);
    }

    [Fact]
    public async Task The_audit_log_never_shows_another_clubs_entries()
    {
        var admin = await AdminAsync();
        var action = $"test.foreign.{Guid.NewGuid():N}"[..40];
        await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            db.AuditLog.Add(new AuditLogEntry { ClubId = club.Id, Action = action, EntityType = "member", EntityId = 1, OccurredAt = DateTimeOffset.UtcNow });
            db.AuditLog.Add(new AuditLogEntry { ClubId = null, Action = action, EntityType = "member", EntityId = 2, OccurredAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });

        var entries = (await admin.GetFromJsonAsync<List<AuditEntryInfo>>($"/api/audit-log?action={action}"))!;

        Assert.Equal(0, entries.Count);
    }

    [Fact]
    public async Task Only_an_admin_reads_the_audit_log()
    {
        var trainer = await UserWithRoleAsync(ClubRoles.Trainer);
        var member = await UserWithRoleAsync(ClubRoles.Member);

        Assert.Equal(HttpStatusCode.Forbidden, (await trainer.GetAsync("/api/audit-log")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/audit-log")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().GetAsync("/api/audit-log")).StatusCode);
    }
}
