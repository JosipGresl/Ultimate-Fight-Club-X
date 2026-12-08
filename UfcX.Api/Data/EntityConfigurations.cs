using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UfcX.Api.Domain;

namespace UfcX.Api.Data;

public class ClubConfiguration : IEntityTypeConfiguration<Club>
{
    public void Configure(EntityTypeBuilder<Club> b)
    {
        b.ToTable("clubs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
    }
}

public class ClubSettingsConfiguration : IEntityTypeConfiguration<ClubSettings>
{
    public void Configure(EntityTypeBuilder<ClubSettings> b)
    {
        b.ToTable("club_settings", t =>
        {
            t.HasCheckConstraint("ck_club_settings_medical_validity", "medical_validity_months > 0");
            t.HasCheckConstraint("ck_club_settings_membership_days", "0 <= ALL (membership_reminder_days)");
            t.HasCheckConstraint("ck_club_settings_medical_days", "0 <= ALL (medical_reminder_days)");
        });

        b.HasKey(x => x.ClubId);
        b.Property(x => x.ClubId).ValueGeneratedNever();
        b.HasOne(x => x.Club).WithOne(c => c.Settings)
            .HasForeignKey<ClubSettings>(x => x.ClubId)
            .OnDelete(DeleteBehavior.Restrict);

        b.Property(x => x.Timezone).HasMaxLength(64).HasDefaultValue("Europe/Zagreb").ValueGeneratedNever();
        b.Property(x => x.Currency).HasColumnType("character(3)").HasDefaultValue("EUR").ValueGeneratedNever();
        b.Property(x => x.MedicalValidityMonths).HasDefaultValue((short)12).ValueGeneratedNever();
        b.Property(x => x.MembershipReminderDays).HasDefaultValueSql("'{7,1}'").ValueGeneratedNever();
        b.Property(x => x.MedicalReminderDays).HasDefaultValueSql("'{30,7}'").ValueGeneratedNever();
    }
}

public class SportConfiguration : IEntityTypeConfiguration<Sport>
{
    public void Configure(EntityTypeBuilder<Sport> b)
    {
        b.ToTable("sports");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.ClubId, x.Id });
        b.HasIndex(x => new { x.ClubId, x.Name }).IsUnique();

        b.Property(x => x.Name).HasMaxLength(80).IsRequired();
        b.Property(x => x.IsActive).HasDefaultValue(true).ValueGeneratedNever();

        b.HasOne(x => x.Club).WithMany().HasForeignKey(x => x.ClubId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class TrainingGroupConfiguration : IEntityTypeConfiguration<TrainingGroup>
{
    public void Configure(EntityTypeBuilder<TrainingGroup> b)
    {
        b.ToTable("training_groups");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.ClubId, x.Id });
        b.HasIndex(x => new { x.ClubId, x.Name }).IsUnique();

        b.Property(x => x.Name).HasMaxLength(120).IsRequired();
        b.Property(x => x.IsActive).HasDefaultValue(true).ValueGeneratedNever();

        b.HasOne(x => x.Sport).WithMany(s => s.Groups)
            .HasForeignKey(x => new { x.ClubId, x.SportId })
            .HasPrincipalKey(s => new { s.ClubId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class MemberConfiguration : IEntityTypeConfiguration<Member>
{
    public void Configure(EntityTypeBuilder<Member> b)
    {
        b.ToTable("members", t =>
        {
            t.HasCheckConstraint("ck_members_left_after_joined", "left_on IS NULL OR left_on >= joined_on");
            t.HasCheckConstraint("ck_members_oib_format", "oib IS NULL OR oib ~ '^[0-9]{11}$'");
            t.HasCheckConstraint("ck_members_birth_date_required", "anonymized_at IS NOT NULL OR date_of_birth IS NOT NULL");
        });

        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.ClubId, x.Id });
        b.HasIndex(x => new { x.ClubId, x.Oib }).IsUnique().HasFilter("oib IS NOT NULL");
        b.HasIndex(x => x.ClubId);

        b.Property(x => x.FullName).HasMaxLength(200).IsRequired();
        b.Property(x => x.Oib).HasColumnType("character(11)");
        b.Property(x => x.MembershipCategory).HasMaxLength(80);
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        b.HasOne(x => x.Club).WithMany().HasForeignKey(x => x.ClubId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class GroupMembershipConfiguration : IEntityTypeConfiguration<GroupMembership>
{
    public void Configure(EntityTypeBuilder<GroupMembership> b)
    {
        b.ToTable("group_memberships", t =>
            t.HasCheckConstraint("ck_group_memberships_left_after_joined", "left_on IS NULL OR left_on >= joined_on"));

        b.HasKey(x => x.Id);
        b.HasIndex(x => x.MemberId);
        // A member cannot be active in the same group twice.
        b.HasIndex(x => new { x.MemberId, x.GroupId }).IsUnique().HasFilter("left_on IS NULL");

        b.HasOne(x => x.Group).WithMany()
            .HasForeignKey(x => new { x.ClubId, x.GroupId })
            .HasPrincipalKey(g => new { g.ClubId, g.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne(x => x.Member).WithMany(m => m.GroupMemberships)
            .HasForeignKey(x => new { x.ClubId, x.MemberId })
            .HasPrincipalKey(m => new { m.ClubId, m.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}