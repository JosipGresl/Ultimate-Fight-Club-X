namespace UfcX.Api.Documents;

public record UploadExamForm(IFormFile File, DateOnly PerformedOn);

public record UploadedDocument(long DocumentId, string Kind);
public record MedicalExamInfo(long Id, DateOnly PerformedOn, DateOnly ValidUntil, long DocumentId);

/// <summary>Metadata only; the scan itself is fetched with /api/documents/{id}/file.</summary>
public record DocumentInfo(long Id, string Kind, string ContentType, int SizeBytes, DateTimeOffset UploadedAt);

/// <summary>
/// Documents is empty for people who may not open scans (trainers); the standings are visible to everyone
/// who may see the member.
/// </summary>
public record MemberDocumentStatus(
    long MemberId,
    string MedicalStanding, DateOnly? MedicalValidUntil, int? MedicalDaysLeft,
    string ConsentRequiredKind, bool ConsentPresent, DateOnly? ConsentSignedOn,
    IReadOnlyList<DocumentInfo> Documents);
