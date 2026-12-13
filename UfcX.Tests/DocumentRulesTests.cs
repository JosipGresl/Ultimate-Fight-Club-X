using UfcX.Core.Documents;
using UfcX.Core.Fees;

namespace UfcX.Tests;

public class DocumentRulesTests
{
    private static byte[] Jpeg => [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 1];
    private static byte[] Png => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private static byte[] Pdf => "%PDF-1.7\n"u8.ToArray();
    private static byte[] Webp => "RIFF\0\0\0\0WEBPVP8 "u8.ToArray();
    private static byte[] Heic => [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'h', (byte)'e', (byte)'i', (byte)'c'];
    private static byte[] Heif => [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'i', (byte)'f', (byte)'1'];

    // ----- what a file really is
    [Fact] public void Jpeg_png_pdf_webp_heic_and_heif_are_recognised()
    {
        Assert.Equal("image/jpeg", FileRules.DetectContentType(Jpeg));
        Assert.Equal("image/png", FileRules.DetectContentType(Png));
        Assert.Equal("application/pdf", FileRules.DetectContentType(Pdf));
        Assert.Equal("image/webp", FileRules.DetectContentType(Webp));
        Assert.Equal("image/heic", FileRules.DetectContentType(Heic));
        Assert.Equal("image/heif", FileRules.DetectContentType(Heif));
    }

    [Fact] public void Text_html_and_executables_are_not_recognised()
    {
        Assert.Null(FileRules.DetectContentType("<html><script>"u8));
        Assert.Null(FileRules.DetectContentType("MZ\x90\0\x03"u8));
        Assert.Null(FileRules.DetectContentType("hello world, not an image"u8));
        Assert.Null(FileRules.DetectContentType([]));
    }

    [Fact] public void A_matching_file_is_accepted() =>
        Assert.Null(FileRules.Validate("image/jpeg", 5000, Jpeg));

    [Fact] public void The_declared_type_must_match_the_content() =>
        Assert.NotNull(FileRules.Validate("image/png", 5000, Jpeg));

    [Fact] public void A_script_named_as_an_image_is_refused() =>
        Assert.NotNull(FileRules.Validate("image/jpeg", 100, "<script>alert(1)</script>"u8));

    [Fact] public void An_empty_file_and_a_file_over_20_MB_are_refused()
    {
        Assert.NotNull(FileRules.Validate("image/jpeg", 0, Jpeg));
        Assert.Null(FileRules.Validate("image/jpeg", FileRules.MaxSizeBytes, Jpeg));
        Assert.NotNull(FileRules.Validate("image/jpeg", FileRules.MaxSizeBytes + 1, Jpeg));
    }

    // ----- file names
    [Theory]
    [InlineData("scan.jpg", "scan.jpg")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\Users\\x\\scan.png", "scan.png")]
    [InlineData("  spaced.pdf  ", "spaced.pdf")]
    [InlineData("a\u0000b\nc.jpg", "abc.jpg")]
    public void File_names_lose_folders_and_control_characters(string input, string expected) =>
        Assert.Equal(expected, FileRules.CleanFileName(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("..")]
    [InlineData("folder/")]
    public void Unusable_file_names_become_null(string? input) =>
        Assert.Null(FileRules.CleanFileName(input));

    [Fact] public void A_very_long_file_name_is_cut_to_255_characters() =>
        Assert.Equal(255, FileRules.CleanFileName(new string('a', 400))!.Length);

    // ----- consents
    [Fact] public void A_minor_needs_a_guardian_consent_with_a_signer()
    {
        Assert.Null(ConsentRules.Validate("guardian", isMinor: true, "Parent Name"));
        Assert.NotNull(ConsentRules.Validate("guardian", isMinor: true, " "));
        Assert.NotNull(ConsentRules.Validate("member", isMinor: true, null));
    }

    [Fact] public void An_adult_gives_their_own_consent()
    {
        Assert.Null(ConsentRules.Validate("member", isMinor: false, null));
        Assert.NotNull(ConsentRules.Validate("guardian", isMinor: false, "Someone"));
    }

    [Fact] public void An_unknown_consent_kind_is_refused() =>
        Assert.NotNull(ConsentRules.Validate("other", false, null));

    // ----- medical exams
    [Fact] public void An_exam_is_valid_for_the_clubs_number_of_months()
    {
        Assert.Equal(new DateOnly(2027, 3, 10), MedicalExamRules.ValidUntil(new DateOnly(2026, 3, 10), 12));
        Assert.Equal(new DateOnly(2027, 2, 28), MedicalExamRules.ValidUntil(new DateOnly(2026, 2, 28), 12));
        Assert.Equal(new DateOnly(2025, 2, 28), MedicalExamRules.ValidUntil(new DateOnly(2024, 2, 29), 12));
    }

    [Fact] public void An_exam_cannot_be_in_the_future_or_very_old()
    {
        var today = new DateOnly(2026, 6, 1);
        Assert.Null(MedicalExamRules.ValidatePerformedOn(today, today, 12));
        Assert.NotNull(MedicalExamRules.ValidatePerformedOn(today.AddDays(1), today, 12));
        Assert.NotNull(MedicalExamRules.ValidatePerformedOn(today.AddYears(-8), today, 12));
    }

    [Theory]
    [InlineData("2026-09-01", MembershipStanding.Active)]
    [InlineData("2026-06-30", MembershipStanding.ExpiringSoon)]   // 29 days left
    [InlineData("2026-06-01", MembershipStanding.ExpiringSoon)]   // the last day
    [InlineData("2026-05-31", MembershipStanding.Expired)]
    public void Medical_standing_warns_30_days_ahead(string validUntil, MembershipStanding expected) =>
        Assert.Equal(expected, MedicalExamRules.Standing(new DateOnly(2026, 6, 1), DateOnly.Parse(validUntil)));

    [Fact] public void No_exam_means_no_standing() =>
        Assert.Equal(MembershipStanding.None, MedicalExamRules.Standing(new DateOnly(2026, 6, 1), null));

    // ----- who may open a scan
    [Theory]
    [InlineData("admin", false, true)]
    [InlineData("trainer", false, false)]
    [InlineData("trainer", true, false)]
    [InlineData("member", true, true)]
    [InlineData("guardian", true, true)]
    [InlineData("member", false, false)]
    public void Scans_open_for_the_admin_and_the_linked_member_only(string role, bool linked, bool expected) =>
        Assert.Equal(expected, DocumentAccess.CanViewFile([role], linked));

    [Fact] public void A_trainer_who_is_also_a_linked_member_can_open_their_own_scan() =>
        Assert.True(DocumentAccess.CanViewFile(["trainer", "member"], linkedToMember: true));

    [Fact] public void Admins_and_trainers_upload_but_members_do_not()
    {
        Assert.True(DocumentAccess.CanUpload(["admin"]));
        Assert.True(DocumentAccess.CanUpload(["trainer"]));
        Assert.False(DocumentAccess.CanUpload(["member"]));
        Assert.False(DocumentAccess.CanUpload(["guardian"]));
    }
}
