using UfcX.Core.Auth;
using UfcX.Core.Fees;

namespace UfcX.Core.Documents;

/// <summary>
/// Who may do what with the scans of consents and medical exams (health data).
/// Trainers upload and see the status, but cannot open the scans themselves.
/// </summary>
public static class DocumentAccess
{
    public static bool CanUpload(IEnumerable<string> roles) =>
        roles.Contains(ClubRoles.Admin) || roles.Contains(ClubRoles.Trainer);

    /// <summary>Admin opens any scan; a member or guardian only the scans of a member they are linked to.</summary>
    public static bool CanViewFile(IEnumerable<string> roles, bool linkedToMember)
    {
        var list = roles.ToList();
        if (list.Contains(ClubRoles.Admin)) return true;
        return linkedToMember && (list.Contains(ClubRoles.Member) || list.Contains(ClubRoles.Guardian));
    }
}

public static class ConsentRules
{
    /// <summary>A minor needs a guardian's consent, an adult gives their own.</summary>
    public static string RequiredKind(bool isMinor) => isMinor ? "guardian" : "member";

    /// <summary>Returns an error message, or null when the consent can be recorded.</summary>
    public static string? Validate(string? kind, bool isMinor, string? signedByName)
    {
        if (kind is not ("member" or "guardian")) return "Nepoznata vrsta suglasnosti.";
        if (kind != RequiredKind(isMinor))
            return isMinor ? "Za maloljetnog člana treba suglasnost roditelja ili skrbnika."
                           : "Punoljetni član daje vlastitu suglasnost.";
        if (kind == "guardian" && string.IsNullOrWhiteSpace(signedByName))
            return "Ime potpisnika je obavezno za suglasnost skrbnika.";
        return null;
    }
}

public static class MedicalExamRules
{
    public const int DefaultValidityMonths = 12;

    /// <summary>An exam is valid until the same date the given number of months later.</summary>
    public static DateOnly ValidUntil(DateOnly performedOn, int months) => performedOn.AddMonths(months);

    /// <summary>Not in the future and not older than the longest sensible validity.</summary>
    public static string? ValidatePerformedOn(DateOnly performedOn, DateOnly today, int months)
    {
        if (performedOn > today) return "Pregled ne može biti u budućnosti.";
        if (ValidUntil(performedOn, months) < today.AddYears(-5)) return "Pregled je prestar.";
        return null;
    }

    /// <summary>The same expiry logic as for memberships: none, active, expiring soon or expired.</summary>
    public static MembershipStanding Standing(DateOnly today, DateOnly? validUntil, int warnDays = 30) =>
        PeriodRules.Standing(today, validUntil, warnDays);
}

public static class FileRules
{
    public const int MaxSizeBytes = 20 * 1024 * 1024;

    /// <summary>
    /// Works out what a file really is from its first bytes, ignoring what the client claims.
    /// Returns the content type, or null when it is none of the allowed kinds.
    /// </summary>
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

    /// <summary>Returns an error message, or null when the upload is acceptable.</summary>
    public static string? Validate(string? declaredContentType, long sizeBytes, ReadOnlySpan<byte> head)
    {
        if (sizeBytes <= 0) return "Datoteka je prazna.";
        if (sizeBytes > MaxSizeBytes) return "Datoteka je veća od 20 MB.";
        var detected = DetectContentType(head);
        if (detected is null) return "Dopušteni su JPEG, PNG, WebP, HEIC/HEIF i PDF.";
        if (!string.Equals(detected, declaredContentType, StringComparison.OrdinalIgnoreCase))
            return "Sadržaj datoteke ne odgovara navedenoj vrsti.";
        return null;
    }

    /// <summary>A file name that is safe to store and show: no folders, no control characters, at most 255 characters.</summary>
    public static string? CleanFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var last = name.Replace('\\', '/').Split('/').Last();
        var cleaned = new string(last.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length > 255) cleaned = cleaned[..255];
        return cleaned.Length == 0 || cleaned is "." or ".." ? null : cleaned;
    }
}
