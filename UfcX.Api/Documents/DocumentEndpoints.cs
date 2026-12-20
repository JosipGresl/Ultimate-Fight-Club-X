using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Api.Members;
using UfcX.Core.Auth;
using UfcX.Core.Documents;

namespace UfcX.Api.Documents;

public static class DocumentEndpoints
{
    public static void MapDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        // Antiforgery is for cookie sessions; these calls are authenticated with a bearer token.
        api.MapPost("/members/{memberId:long}/medical-exams", UploadExam).DisableAntiforgery();
        api.MapPost("/members/{memberId:long}/consents", UploadConsent).DisableAntiforgery();
        api.MapGet("/members/{memberId:long}/documents", GetStatus);
        api.MapGet("/documents/{documentId:long}/file", DownloadFile);
        api.MapDelete("/documents/{documentId:long}", DeleteDocument);
        api.MapPost("/members/{memberId:long}/consents/revoke", RevokeConsents);
    }

    private static IResult Problem(string title, int status) => Results.Problem(title: title, statusCode: status);

    private static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    private static void Audit(UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time,
        string action, string entityType, long entityId) =>
        db.AuditLog.Add(new AuditLogEntry
        {
            ClubId = user.GetClubId(), UserId = user.GetUserId(), Action = action,
            EntityType = entityType, EntityId = entityId, OccurredAt = time.GetUtcNow(),
            IpAddress = http.Connection.RemoteIpAddress
        });

    /// <summary>Reads and checks the uploaded file. Returns the bytes, or an error result.</summary>
    private static async Task<(byte[]? Content, IResult? Error)> ReadUploadAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null) return (null, Invalid("file", "Datoteka je obavezna."));
        if (file.Length > FileRules.MaxSizeBytes) return (null, Invalid("file", "Datoteka je veća od 20 MB."));

        await using var input = file.OpenReadStream();
        using var buffer = new MemoryStream((int)file.Length);
        await input.CopyToAsync(buffer, ct);
        var content = buffer.ToArray();

        var error = FileRules.Validate(file.ContentType, content.Length, content.AsSpan(0, Math.Min(content.Length, 16)));
        return error is null ? (content, null) : (null, Invalid("file", error));
    }

    /// <summary>Saves the file, then runs the database part; the file is removed again if the database part fails.</summary>
    private static async Task<IResult> StoreAsync(
        IFileStore store, string key, byte[] content, CancellationToken ct, Func<Task<IResult>> saveToDatabase)
    {
        await store.SaveAsync(key, content, ct);
        try
        {
            return await saveToDatabase();
        }
        catch
        {
            await store.DeleteAsync(key, CancellationToken.None);
            throw;
        }
    }

    private static Document NewDocument(long clubId, long memberId, string kind, IFormFile file, byte[] content,
        string key, long userId, DateTimeOffset now) => new()
    {
        ClubId = clubId, MemberId = memberId, Kind = kind, StorageKey = key,
        OriginalFilename = FileRules.CleanFileName(file.FileName),
        ContentType = FileRules.DetectContentType(content)!, SizeBytes = content.Length,
        Sha256 = Convert.ToHexStringLower(SHA256.HashData(content)),
        UploadedByUserId = userId, UploadedAt = now
    };

    // ----- uploads -------------------------------------------------------------------------

    private static async Task<IResult> UploadExam(
        long memberId, [FromForm] UploadExamForm form, UfcxDbContext db, IFileStore store,
        ClaimsPrincipal user, HttpContext http, TimeProvider time, CancellationToken ct)
    {
        if (!DocumentAccess.CanUpload(user.GetRoles())) return Results.Forbid();

        var member = await MemberEndpoints.Visible(db, user).AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId, ct);
        if (member is null) return Results.NotFound();

        var clubId = user.GetClubId();
        var today = await ClubClock.TodayAsync(db, clubId, time);
        var months = (int?)await db.ClubSettings.Where(s => s.ClubId == clubId)
            .Select(s => (short?)s.MedicalValidityMonths).FirstOrDefaultAsync(ct) ?? MedicalExamRules.DefaultValidityMonths;

        var dateError = MedicalExamRules.ValidatePerformedOn(form.PerformedOn, today, months);
        if (dateError is not null) return Invalid("performedOn", dateError);

        var (content, error) = await ReadUploadAsync(form.File, ct);
        if (error is not null) return error;

        var key = $"{clubId}/{memberId}/{Guid.NewGuid():N}";
        return await StoreAsync(store, key, content!, ct, async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var document = NewDocument(clubId, memberId, DocumentKinds.MedicalExam, form.File, content!, key, user.GetUserId(), time.GetUtcNow());
            db.Set<Document>().Add(document);
            await db.SaveChangesAsync(ct);

            var exam = new MedicalExam
            {
                ClubId = clubId, MemberId = memberId, PerformedOn = form.PerformedOn,
                ValidUntil = MedicalExamRules.ValidUntil(form.PerformedOn, months),
                DocumentId = document.Id, RecordedByUserId = user.GetUserId()
            };
            db.Set<MedicalExam>().Add(exam);
            Audit(db, http, user, time, "document.upload", "document", document.Id);

            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                await store.DeleteAsync(key, CancellationToken.None);
                return Problem("Za taj datum već postoji pregled.", StatusCodes.Status409Conflict);
            }

            await tx.CommitAsync(ct);
            return Results.Created($"/api/members/{memberId}/documents",
                new MedicalExamInfo(exam.Id, exam.PerformedOn, exam.ValidUntil, document.Id));
        });
    }

    private static async Task<IResult> UploadConsent(
        long memberId, HttpRequest request, UfcxDbContext db, IFileStore store,
        ClaimsPrincipal user, HttpContext http, TimeProvider time, CancellationToken ct)
    {
        if (!DocumentAccess.CanUpload(user.GetRoles())) return Results.Forbid();

        var member = await MemberEndpoints.Visible(db, user).AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId, ct);
        if (member is null) return Results.NotFound();

        // The form fields are read by hand: a missing optional field is simply an empty value.
        if (!request.HasFormContentType) return Invalid("file", "Očekuje se multipart/form-data.");
        var form = await request.ReadFormAsync(ct);
        var file = form.Files.GetFile("file");
        var kind = form["kind"].ToString();
        var signedByName = form["signedByName"].ToString();
        if (!DateOnly.TryParse(form["signedOn"].ToString(), System.Globalization.CultureInfo.InvariantCulture, out var signedOn))
            return Invalid("signedOn", "Neispravan datum potpisa.");

        var clubId = user.GetClubId();
        var today = await ClubClock.TodayAsync(db, clubId, time);
        var isMinor = member.DateOfBirth is { } dob && AgeRules.IsMinor(dob, today);

        var consentError = ConsentRules.Validate(kind, isMinor, signedByName);
        if (consentError is not null) return Invalid("kind", consentError);
        if (signedOn > today) return Invalid("signedOn", "Datum potpisa ne može biti u budućnosti.");

        var (content, error) = await ReadUploadAsync(file, ct);
        if (error is not null) return error;

        var documentKind = kind == ConsentKinds.Guardian ? DocumentKinds.GuardianConsent : DocumentKinds.MemberConsent;
        var key = $"{clubId}/{memberId}/{Guid.NewGuid():N}";
        return await StoreAsync(store, key, content!, ct, async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var document = NewDocument(clubId, memberId, documentKind, file!, content!, key, user.GetUserId(), time.GetUtcNow());
            db.Set<Document>().Add(document);
            await db.SaveChangesAsync(ct);

            db.Set<MemberConsent>().Add(new MemberConsent
            {
                ClubId = clubId, MemberId = memberId, Kind = kind, SignedOn = signedOn,
                SignedByName = string.IsNullOrWhiteSpace(signedByName) ? null : signedByName.Trim(),
                DocumentId = document.Id, RecordedByUserId = user.GetUserId()
            });
            Audit(db, http, user, time, "document.upload", "document", document.Id);
            await db.SaveChangesAsync(ct);

            await tx.CommitAsync(ct);
            return Results.Created($"/api/members/{memberId}/documents", new UploadedDocument(document.Id, documentKind));
        });
    }

    // ----- status and download -------------------------------------------------------------

    private static async Task<IResult> GetStatus(
        long memberId, UfcxDbContext db, ClaimsPrincipal user, TimeProvider time, CancellationToken ct)
    {
        var member = await MemberEndpoints.Visible(db, user).AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId, ct);
        if (member is null) return Results.NotFound();

        var clubId = user.GetClubId();
        var userId = user.GetUserId();
        var today = await ClubClock.TodayAsync(db, clubId, time);
        var warnDays = (await db.ClubSettings.Where(s => s.ClubId == clubId)
            .Select(s => s.MedicalReminderDays).FirstOrDefaultAsync(ct))?.Max() ?? 30;

        DateOnly? validUntil = await db.Set<MedicalExam>()
            .Where(e => e.ClubId == clubId && e.MemberId == memberId)
            .Select(e => (DateOnly?)e.ValidUntil).MaxAsync(ct);

        var isMinor = member.DateOfBirth is { } dob && AgeRules.IsMinor(dob, today);
        var requiredKind = ConsentRules.RequiredKind(isMinor);
        DateOnly? signedOn = await db.Set<MemberConsent>()
            .Where(c => c.ClubId == clubId && c.MemberId == memberId && c.Kind == requiredKind && c.RevokedOn == null)
            .Select(c => (DateOnly?)c.SignedOn).MaxAsync(ct);

        var linked = await db.MemberUserLinks.AnyAsync(l => l.ClubId == clubId && l.MemberId == memberId && l.UserId == userId, ct);
        var documents = new List<DocumentInfo>();
        if (DocumentAccess.CanViewFile(user.GetRoles(), linked))
            documents = await db.Set<Document>().AsNoTracking()
                .Where(d => d.ClubId == clubId && d.MemberId == memberId && d.DeletedAt == null)
                .OrderByDescending(d => d.UploadedAt)
                .Select(d => new DocumentInfo(d.Id, d.Kind, d.ContentType, d.SizeBytes, d.UploadedAt))
                .ToListAsync(ct);

        return Results.Ok(new MemberDocumentStatus(
            memberId,
            MedicalExamRules.Standing(today, validUntil, warnDays).ToString(), validUntil,
            validUntil is { } v ? v.DayNumber - today.DayNumber : null,
            requiredKind, signedOn is not null, signedOn, documents));
    }

    private static async Task<IResult> DownloadFile(
        long documentId, UfcxDbContext db, IFileStore store, ClaimsPrincipal user,
        HttpContext http, TimeProvider time, CancellationToken ct)
    {
        var clubId = user.GetClubId();
        var userId = user.GetUserId();

        var document = await db.Set<Document>().AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && d.ClubId == clubId && d.DeletedAt == null, ct);
        if (document is null) return Results.NotFound();

        var linked = await db.MemberUserLinks.AnyAsync(
            l => l.ClubId == clubId && l.MemberId == document.MemberId && l.UserId == userId, ct);
        // Not allowed looks exactly like not found.
        if (!DocumentAccess.CanViewFile(user.GetRoles(), linked)) return Results.NotFound();

        var stream = await store.OpenReadAsync(document.StorageKey, ct);
        if (stream is null) return Results.NotFound();

        // The access is written down before the file is handed over.
        Audit(db, http, user, time, "document.view", "document", document.Id);
        await db.SaveChangesAsync(ct);

        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(stream, document.ContentType, document.OriginalFilename ?? $"document-{document.Id}");
    }

    // ----- taking a document or a consent back (admin) ---------------------------------------

    /// <summary>The day a consent ends: today, but never before it was signed (the database checks that too).</summary>
    private static DateOnly EndDay(DateOnly today, DateOnly signedOn) => today < signedOn ? signedOn : today;

    /// <summary>
    /// Deletes a scan that was uploaded by mistake (admin). The record stays with a deletion date, the file itself is
    /// removed from storage. What rested on the scan goes with it: a medical exam is removed (so the right scan can be
    /// uploaded for the same date), a consent is ended, so the member is again missing a consent.
    /// </summary>
    private static async Task<IResult> DeleteDocument(
        long documentId, UfcxDbContext db, IFileStore store, ClaimsPrincipal user,
        HttpContext http, TimeProvider time, CancellationToken ct)
    {
        if (!user.GetRoles().Contains(ClubRoles.Admin)) return Results.Forbid();

        var clubId = user.GetClubId();
        var document = await db.Set<Document>()
            .FirstOrDefaultAsync(d => d.Id == documentId && d.ClubId == clubId && d.DeletedAt == null, ct);
        if (document is null) return Results.NotFound();

        var today = await ClubClock.TodayAsync(db, clubId, time);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        document.DeletedAt = time.GetUtcNow();

        var exams = await db.Set<MedicalExam>().Where(e => e.ClubId == clubId && e.DocumentId == documentId).ToListAsync(ct);
        db.Set<MedicalExam>().RemoveRange(exams);

        var consents = await db.Set<MemberConsent>()
            .Where(c => c.ClubId == clubId && c.DocumentId == documentId && c.RevokedOn == null).ToListAsync(ct);
        foreach (var consent in consents) consent.RevokedOn = EndDay(today, consent.SignedOn);

        Audit(db, http, user, time, "document.delete", "document", document.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        // After the commit: if the file cannot be removed the document is already gone for everyone, and the
        // unreferenced file can be removed by hand.
        try { await store.DeleteAsync(document.StorageKey, CancellationToken.None); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }

        return Results.NoContent();
    }

    /// <summary>
    /// The member withdraws consent (admin): every consent of the member that has not ended ends today. The scans stay
    /// as the record of what was signed. A new consent can be recorded afterwards.
    /// </summary>
    private static async Task<IResult> RevokeConsents(
        long memberId, UfcxDbContext db, ClaimsPrincipal user, HttpContext http, TimeProvider time, CancellationToken ct)
    {
        if (!user.GetRoles().Contains(ClubRoles.Admin)) return Results.Forbid();

        var member = await MemberEndpoints.Visible(db, user).AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId, ct);
        if (member is null) return Results.NotFound();

        var clubId = user.GetClubId();
        var active = await db.Set<MemberConsent>()
            .Where(c => c.ClubId == clubId && c.MemberId == memberId && c.RevokedOn == null).ToListAsync(ct);
        if (active.Count == 0) return Problem("Član nema aktivnu suglasnost.", StatusCodes.Status409Conflict);

        var today = await ClubClock.TodayAsync(db, clubId, time);
        foreach (var consent in active) consent.RevokedOn = EndDay(today, consent.SignedOn);

        Audit(db, http, user, time, "consent.revoke", "member", memberId);
        await db.SaveChangesAsync(ct);

        return Results.NoContent();
    }
}
