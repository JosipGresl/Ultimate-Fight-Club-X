using System.Globalization;
using System.Net;

namespace UfcX.Client;

/// <summary>What the server knows about one scan (the file itself is fetched separately).</summary>
public record DocumentInfo(long Id, string Kind, string ContentType, int SizeBytes, DateTimeOffset UploadedAt);

/// <summary>
/// Medical exam and consent of one member. Documents is empty for roles that may not open scans (trainers):
/// they see the standings only.
/// </summary>
public record MemberDocumentStatus(
    long MemberId,
    string MedicalStanding, DateOnly? MedicalValidUntil, int? MedicalDaysLeft,
    string ConsentRequiredKind, bool ConsentPresent, DateOnly? ConsentSignedOn,
    List<DocumentInfo> Documents);

public record UploadedDocument(long DocumentId, string Kind);

public record MedicalExamInfo(long Id, DateOnly PerformedOn, DateOnly ValidUntil, long DocumentId);

/// <summary>A file the person picked or photographed, read into memory (at most 20 MB).</summary>
public record PickedFile(string FileName, byte[] Content);

public record DownloadedFile(string FileName, string ContentType, byte[] Content);

/// <summary>The calls the documents screen makes, as typed methods on top of ApiClient.</summary>
public static class StaffDocumentsApi
{
    public static Task<MemberDocumentStatus> GetDocumentsAsync(this ApiClient api, long memberId, CancellationToken ct = default) =>
        api.GetAsync<MemberDocumentStatus>($"api/members/{memberId}/documents", ct);

    /// <summary>Records a medical exam with its scan. The file is checked here first so a wrong file is refused before the upload.</summary>
    public static Task<MedicalExamInfo> UploadMedicalExamAsync(this ApiClient api, long memberId, DateOnly performedOn,
        PickedFile file, CancellationToken ct = default)
    {
        var (contentType, error) = DocumentTexts.CheckFile(file);
        if (error is not null) throw new ApiException(HttpStatusCode.BadRequest, error);

        return api.UploadAsync<MedicalExamInfo>($"api/members/{memberId}/medical-exams", file.FileName, contentType!, file.Content,
            new Dictionary<string, string> { ["performedOn"] = DocumentTexts.IsoDate(performedOn) }, ct);
    }

    /// <summary>Records a signed consent with its scan; kind is "member" or "guardian" (the name is required for a guardian).</summary>
    public static Task<UploadedDocument> UploadConsentAsync(this ApiClient api, long memberId, string kind, DateOnly signedOn,
        string? signedByName, PickedFile file, CancellationToken ct = default)
    {
        var (contentType, error) = DocumentTexts.CheckFile(file);
        if (error is not null) throw new ApiException(HttpStatusCode.BadRequest, error);

        var fields = new Dictionary<string, string>
        {
            ["kind"] = kind,
            ["signedOn"] = DocumentTexts.IsoDate(signedOn),
            ["signedByName"] = signedByName?.Trim() ?? ""
        };
        return api.UploadAsync<UploadedDocument>($"api/members/{memberId}/consents", file.FileName, contentType!, file.Content, fields, ct);
    }

    public static Task<DownloadedFile> DownloadDocumentAsync(this ApiClient api, long documentId, CancellationToken ct = default) =>
        api.DownloadAsync($"api/documents/{documentId}/file", ct);
}

/// <summary>Texts and small rules for the documents screen (no UI, so they can be tested).</summary>
public static class DocumentTexts
{
    public const int MaxSizeBytes = 20 * 1024 * 1024;

    public const string MedicalExamKind = "medical_exam";
    public const string MemberConsentKind = "member_consent";
    public const string GuardianConsentKind = "guardian_consent";

    /// <summary>The date the way the server reads it from a form, whatever the phone's language is.</summary>
    public static string IsoDate(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string ConsentLabel(string requiredKind) =>
        requiredKind == "guardian" ? "Suglasnost skrbnika" : "Suglasnost člana";

    public static string KindLabel(string kind) => kind switch
    {
        MedicalExamKind => "Liječnički pregled",
        MemberConsentKind => "Suglasnost člana",
        GuardianConsentKind => "Suglasnost skrbnika",
        _ => "Dokument"
    };

    public static Display Medical(string standing, DateOnly? validUntil, int? daysLeft) => standing switch
    {
        FeeTexts.None => new("Nema liječničkog pregleda", Tone.Bad),
        FeeTexts.Expired when validUntil is { } until => new($"Pregled je istekao {ProfileTexts.Date(until)}", Tone.Bad),
        FeeTexts.ExpiringSoon when validUntil is { } until =>
            new($"Pregled vrijedi do {ProfileTexts.Date(until)}" + (daysLeft is { } d and >= 0 ? $" (još {ProfileTexts.Days(d)})" : ""), Tone.Warning),
        FeeTexts.Active when validUntil is { } until => new($"Pregled vrijedi do {ProfileTexts.Date(until)}", Tone.Good),
        _ => new("Nepoznato stanje", Tone.Neutral)
    };

    public static Display Consent(string requiredKind, bool present, DateOnly? signedOn) =>
        present && signedOn is { } on
            ? new($"{ConsentLabel(requiredKind)} potpisana {ProfileTexts.Date(on)}", Tone.Good)
            : new($"{ConsentLabel(requiredKind)} nedostaje", Tone.Bad);

    /// <summary>The line under one scan in the list: what it is, how big, when it was added (in the given time zone).</summary>
    public static string DocumentLine(DocumentInfo document, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(document.UploadedAt, zone);
        return $"{KindLabel(document.Kind)} · {SizeText(document.SizeBytes)} · {ProfileTexts.Date(DateOnly.FromDateTime(local.DateTime))}";
    }

    public static string SizeText(int bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{Math.Round(bytes / 1024.0):0} KB";
        return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',') + " MB";
    }

    /// <summary>Looks at the first bytes, the same way the server does, and ignores what the file is called.</summary>
    public static string? DetectContentType(ReadOnlySpan<byte> head)
    {
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return "image/jpeg";
        if (head.Length >= 8 && head[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return "image/png";
        if (head.Length >= 5 && head[..5].SequenceEqual("%PDF-"u8)) return "application/pdf";
        if (head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head.Slice(8, 4).SequenceEqual("WEBP"u8)) return "image/webp";
        if (head.Length >= 12 && head.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            var brand = System.Text.Encoding.ASCII.GetString(head.Slice(8, 4));
            if (brand is "heic" or "heix" or "hevc" or "hevx" or "heim" or "heis") return "image/heic";
            if (brand is "mif1" or "msf1" or "heif") return "image/heif";
        }
        return null;
    }

    /// <summary>The content type to send, or an error text when the file would be refused anyway.</summary>
    public static (string? ContentType, string? Error) CheckFile(PickedFile file)
    {
        if (file.Content.Length == 0) return (null, "Datoteka je prazna.");
        if (file.Content.Length > MaxSizeBytes) return (null, "Datoteka je veća od 20 MB.");
        var type = DetectContentType(file.Content.AsSpan(0, Math.Min(file.Content.Length, 16)));
        return type is null ? (null, "Dopušteni su JPEG, PNG, WebP, HEIC/HEIF i PDF.") : (type, null);
    }

    /// <summary>A guardian's consent needs the name of whoever signed it.</summary>
    public static string? ConsentNameError(string requiredKind, string? name) =>
        requiredKind == "guardian" && string.IsNullOrWhiteSpace(name) ? "Upiši ime osobe koja je potpisala." : null;

    /// <summary>Only an admin opens scans; a trainer records them and sees the standing.</summary>
    public static bool CanOpenScans(bool isAdmin) => isAdmin;
}
