using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UfcX.Api.Domain;

namespace UfcX.Api.Data;

public class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> b)
    {
        b.ToTable("app_users");
        b.HasKey(x => x.Id);
        b.Property(x => x.Email).HasMaxLength(320).IsRequired();
        b.Property(x => x.PasswordHash).IsRequired();
        b.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
        b.Property(x => x.IsActive).HasDefaultValue(true).ValueGeneratedNever();
        b.Property(x => x.TokenVersion).HasDefaultValue(0).ValueGeneratedNever();
        b.Property(x => x.MustChangePassword).HasDefaultValue(false).ValueGeneratedNever();
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
        // The case-insensitive unique index on lower(email) is created in the migration (SQL).
    }
}

public class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.ToTable("refresh_tokens", t =>
            t.HasCheckConstraint("ck_refresh_tokens_expires_after_created", "expires_at > created_at"));

        b.HasKey(x => x.Id);
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.UserId);
        b.HasIndex(x => x.FamilyId);

        b.Property(x => x.TokenHash).HasColumnType("character(64)").IsRequired();
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Club>().WithMany().HasForeignKey(x => x.ClubId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ClubUserRoleConfiguration : IEntityTypeConfiguration<ClubUserRole>
{
    public void Configure(EntityTypeBuilder<ClubUserRole> b)
    {
        b.ToTable("club_user_roles", t =>
            t.HasCheckConstraint("ck_club_user_roles_role", "role IN ('admin','trainer','member','guardian')"));

        b.HasKey(x => new { x.ClubId, x.UserId, x.Role });
        b.Property(x => x.Role).HasMaxLength(20);

        b.HasOne(x => x.Club).WithMany().HasForeignKey(x => x.ClubId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class GroupTrainerConfiguration : IEntityTypeConfiguration<GroupTrainer>
{
    public void Configure(EntityTypeBuilder<GroupTrainer> b)
    {
        b.ToTable("group_trainers");
        b.HasKey(x => new { x.GroupId, x.UserId });
        b.HasIndex(x => x.UserId);

        // Always 'trainer'. A foreign key added in the migration (club_id, user_id, role)
        // -> club_user_roles checks that the user really is a trainer of this club.
        b.Property(x => x.Role).HasMaxLength(20).HasComputedColumnSql("'trainer'::varchar(20)", stored: true);

        b.HasOne(x => x.Group).WithMany()
            .HasForeignKey(x => new { x.ClubId, x.GroupId })
            .HasPrincipalKey(g => new { g.ClubId, g.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class MemberUserLinkConfiguration : IEntityTypeConfiguration<MemberUserLink>
{
    public void Configure(EntityTypeBuilder<MemberUserLink> b)
    {
        b.ToTable("member_user_links", t =>
            t.HasCheckConstraint("ck_member_user_links_access_as", "access_as IN ('member','guardian')"));

        b.HasKey(x => new { x.MemberId, x.UserId });
        b.Property(x => x.AccessAs).HasMaxLength(20).IsRequired();
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        // At most one account acts as "the member", and an account can be that for one member only.
        b.HasIndex(x => x.MemberId).IsUnique().HasFilter("access_as = 'member'")
            .HasDatabaseName("ux_links_one_self_per_member");
        b.HasIndex(x => new { x.ClubId, x.UserId }).IsUnique().HasFilter("access_as = 'member'")
            .HasDatabaseName("ux_links_one_member_per_self_user");

        // The foreign key (club_id, user_id, access_as) -> club_user_roles is added in the migration.
        b.HasOne(x => x.Member).WithMany()
            .HasForeignKey(x => new { x.ClubId, x.MemberId })
            .HasPrincipalKey(m => new { m.ClubId, m.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class InvitationConfiguration : IEntityTypeConfiguration<Invitation>
{
    public void Configure(EntityTypeBuilder<Invitation> b)
    {
        b.ToTable("invitations", t =>
        {
            t.HasCheckConstraint("ck_invitations_role", "role IN ('admin','trainer','member','guardian')");
            t.HasCheckConstraint("ck_invitations_member_matches_role", "(role IN ('member','guardian')) = (member_id IS NOT NULL)");
            t.HasCheckConstraint("ck_invitations_expires_after_created", "expires_at > created_at");
            t.HasCheckConstraint("ck_invitations_accepted_pair", "(accepted_at IS NULL) = (accepted_user_id IS NULL)");
            t.HasCheckConstraint("ck_invitations_approved_pair", "(approved_at IS NULL) = (approved_by_user_id IS NULL)");
        });

        b.HasKey(x => x.Id);
        b.HasIndex(x => x.TokenHash).IsUnique();

        b.Property(x => x.Email).HasMaxLength(320).IsRequired();
        b.Property(x => x.Role).HasMaxLength(20).IsRequired();
        b.Property(x => x.TokenHash).HasColumnType("character(64)").IsRequired();
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        b.HasOne<Club>().WithMany().HasForeignKey(x => x.ClubId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.InvitedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.AcceptedUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ApprovedByUserId).OnDelete(DeleteBehavior.Restrict);
        // The composite foreign key (club_id, member_id) -> members is added in the migration,
        // because member_id is optional.
    }
}

public class TrainingSessionConfiguration : IEntityTypeConfiguration<TrainingSession>
{
    public void Configure(EntityTypeBuilder<TrainingSession> b)
    {
        b.ToTable("training_sessions", t =>
            t.HasCheckConstraint("ck_training_sessions_end_after_start", "ends_at > starts_at"));

        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.ClubId, x.Id });
        b.HasIndex(x => new { x.GroupId, x.StartsAt });

        b.HasOne(x => x.Group).WithMany()
            .HasForeignKey(x => new { x.ClubId, x.GroupId })
            .HasPrincipalKey(g => new { g.ClubId, g.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.TrainerUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class AttendanceConfiguration : IEntityTypeConfiguration<Attendance>
{
    public void Configure(EntityTypeBuilder<Attendance> b)
    {
        b.ToTable("attendance", t =>
            t.HasCheckConstraint("ck_attendance_status", "status IN ('present','absent','excused')"));

        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.SessionId, x.MemberId }).IsUnique();
        b.HasIndex(x => x.MemberId);

        b.Property(x => x.Status).HasMaxLength(16).HasDefaultValue(AttendanceStatus.Present).IsRequired();
        b.Property(x => x.RecordedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        b.HasOne(x => x.Session).WithMany()
            .HasForeignKey(x => new { x.ClubId, x.SessionId })
            .HasPrincipalKey(s => new { s.ClubId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne(x => x.Member).WithMany()
            .HasForeignKey(x => new { x.ClubId, x.MemberId })
            .HasPrincipalKey(m => new { m.ClubId, m.Id })
            .OnDelete(DeleteBehavior.Cascade);

        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.RecordedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}