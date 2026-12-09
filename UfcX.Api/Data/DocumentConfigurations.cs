using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UfcX.Api.Domain;

namespace UfcX.Api.Data;

public class DocumentConfiguration : IEntityTypeConfiguration<Document>
{
    public void Configure(EntityTypeBuilder<Document> b)
    {
        b.ToTable("documents", t =>
        {
            t.HasCheckConstraint("ck_documents_kind", "kind IN ('member_consent','guardian_consent','medical_exam')");
            t.HasCheckConstraint("ck_documents_content_type",
                "content_type IN ('image/jpeg','image/png','image/webp','image/heic','image/heif','application/pdf')");
            t.HasCheckConstraint("ck_documents_size", "size_bytes > 0 AND size_bytes <= 20971520");
        });

        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.ClubId, x.Id });
        // Target of the consent and exam foreign keys: it forces a scan to belong to the
        // same member and to be of the matching kind.
        b.HasAlternateKey(x => new { x.ClubId, x.MemberId, x.Id, x.Kind });
        b.HasIndex(x => x.StorageKey).IsUnique();
        b.HasIndex(x => x.MemberId);

        b.Property(x => x.Kind).HasMaxLength(30).IsRequired();
        b.Property(x => x.StorageKey).IsRequired();
        b.Property(x => x.OriginalFilename).HasMaxLength(255);
        b.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
        b.Property(x => x.Sha256).HasColumnType("character(64)");
        b.Property(x => x.UploadedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        // Restrict on purpose: a database delete must never leave an orphaned file in storage.
        b.HasOne(x => x.Member).WithMany()
            .HasForeignKey(x => new { x.ClubId, x.MemberId })
            .HasPrincipalKey(m => new { m.ClubId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UploadedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class MemberConsentConfiguration : IEntityTypeConfiguration<MemberConsent>
{
    public void Configure(EntityTypeBuilder<MemberConsent> b)
    {
        b.ToTable("member_consents", t =>
        {
            t.HasCheckConstraint("ck_member_consents_kind", "kind IN ('member','guardian')");
            t.HasCheckConstraint("ck_member_consents_guardian_signer", "kind = 'member' OR signed_by_name IS NOT NULL");
            t.HasCheckConstraint("ck_member_consents_revoked_after_signed", "revoked_on IS NULL OR revoked_on >= signed_on");
        });

        b.HasKey(x => x.Id);
        b.HasIndex(x => x.MemberId);

        b.Property(x => x.Kind).HasMaxLength(10).IsRequired();
        b.Property(x => x.SignedByName).HasMaxLength(200);
        b.Property(x => x.DocumentKind).HasMaxLength(30)
            .HasComputedColumnSql(
                "CASE kind WHEN 'member' THEN 'member_consent' ELSE 'guardian_consent' END",
                stored: true);
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        b.HasOne(x => x.Member).WithMany()
            .HasForeignKey(x => new { x.ClubId, x.MemberId })
            .HasPrincipalKey(m => new { m.ClubId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.RecordedByUserId).OnDelete(DeleteBehavior.Restrict);
        // The foreign key (club_id, member_id, document_id, document_kind) -> documents is
        // added in the migration (SQL), because document_id is optional.
    }
}

public class MedicalExamConfiguration : IEntityTypeConfiguration<MedicalExam>
{
    public void Configure(EntityTypeBuilder<MedicalExam> b)
    {
        b.ToTable("medical_exams", t =>
            t.HasCheckConstraint("ck_medical_exams_valid_after_performed", "valid_until > performed_on"));

        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.MemberId, x.PerformedOn }).IsUnique();
        b.HasIndex(x => new { x.MemberId, x.ValidUntil });

        b.Property(x => x.DocumentKind).HasMaxLength(30)
            .HasComputedColumnSql("'medical_exam'::varchar(30)", stored: true);
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        b.HasOne(x => x.Member).WithMany()
            .HasForeignKey(x => new { x.ClubId, x.MemberId })
            .HasPrincipalKey(m => new { m.ClubId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.RecordedByUserId).OnDelete(DeleteBehavior.Restrict);
        // The foreign key to documents is added in the migration (SQL), as for consents.
    }
}