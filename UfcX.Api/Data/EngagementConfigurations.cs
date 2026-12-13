using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UfcX.Api.Domain;

namespace UfcX.Api.Data;

public class CompetitionConfiguration : IEntityTypeConfiguration<Competition>
{
    public void Configure(EntityTypeBuilder<Competition> b)
    {
        b.ToTable("competitions", t =>
        {
            t.HasCheckConstraint("ck_competitions_end_after_start", "ends_on IS NULL OR ends_on >= starts_on");
            t.HasCheckConstraint("ck_competitions_deadline_before_start",
                "registration_deadline IS NULL OR registration_deadline <= starts_on");
        });

        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.ClubId, x.Id });
        b.HasIndex(x => new { x.ClubId, x.StartsOn });

        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.Property(x => x.Location).HasMaxLength(200);
        b.Property(x => x.ExternalUrl).HasMaxLength(500);
        b.Property(x => x.IsPublished).HasDefaultValue(false).ValueGeneratedNever();
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        // club_id must reference clubs even when sport_id is empty.
        b.HasOne<Club>().WithMany().HasForeignKey(x => x.ClubId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        // The foreign key (club_id, sport_id) -> sports is added in the migration (SQL),
        // because sport_id is optional.
    }
}

public class CompetitionEntryConfiguration : IEntityTypeConfiguration<CompetitionEntry>
{
    public void Configure(EntityTypeBuilder<CompetitionEntry> b)
    {
        b.ToTable("competition_entries", t =>
        {
            t.HasCheckConstraint("ck_competition_entries_status", "status IN ('registered','withdrawn','competed')");
            t.HasCheckConstraint("ck_competition_entries_placement", "placement > 0");
        });

        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.CompetitionId, x.MemberId }).IsUnique();

        b.Property(x => x.Status).HasMaxLength(12).HasDefaultValue(EntryStatus.Registered).IsRequired();
        b.Property(x => x.Category).HasMaxLength(100);
        b.Property(x => x.ResultNote).HasMaxLength(500);
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        b.HasOne(x => x.Competition).WithMany()
            .HasForeignKey(x => new { x.ClubId, x.CompetitionId })
            .HasPrincipalKey(c => new { c.ClubId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);

        b.HasOne(x => x.Member).WithMany()
            .HasForeignKey(x => new { x.ClubId, x.MemberId })
            .HasPrincipalKey(m => new { m.ClubId, m.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.ToTable("notifications", t =>
            t.HasCheckConstraint("ck_notifications_type", "type IN ('membership_expiring','membership_expired'," +
                "'medical_expiring','medical_expired','consent_missing','payment_succeeded','payment_failed'," +
                "'competition_published','custom')"));

        b.HasKey(x => x.Id);
        // The daily job is idempotent thanks to this key.
        b.HasIndex(x => new { x.RecipientUserId, x.DedupeKey }).IsUnique();
        b.HasIndex(x => new { x.RecipientUserId, x.CreatedAt }).IsDescending(false, true);
        b.HasIndex(x => x.RecipientUserId).HasFilter("read_at IS NULL").HasDatabaseName("ix_notifications_unread");

        b.Property(x => x.Type).HasMaxLength(40).IsRequired();
        b.Property(x => x.Title).HasMaxLength(200).IsRequired();
        b.Property(x => x.Body).IsRequired();
        b.Property(x => x.DedupeKey).HasMaxLength(200).IsRequired();
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        b.HasOne<Club>().WithMany().HasForeignKey(x => x.ClubId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.RecipientUserId).OnDelete(DeleteBehavior.Restrict);
        // The foreign key (club_id, member_id) -> members (cascade) is added in the migration
        // (SQL), because member_id is optional.
    }
}

public class NotificationDeliveryConfiguration : IEntityTypeConfiguration<NotificationDelivery>
{
    public void Configure(EntityTypeBuilder<NotificationDelivery> b)
    {
        b.ToTable("notification_deliveries", t =>
        {
            t.HasCheckConstraint("ck_notification_deliveries_channel", "channel IN ('push','email')");
            t.HasCheckConstraint("ck_notification_deliveries_status", "status IN ('pending','sent','failed','skipped')");
            t.HasCheckConstraint("ck_notification_deliveries_sent_time", "status <> 'sent' OR sent_at IS NOT NULL");
        });

        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.NotificationId, x.Channel }).IsUnique();
        b.HasIndex(x => x.Status).HasFilter("status IN ('pending','failed')").HasDatabaseName("ix_deliveries_pending");

        b.Property(x => x.Channel).HasMaxLength(10).IsRequired();
        b.Property(x => x.Status).HasMaxLength(10).HasDefaultValue(DeliveryStatus.Pending).IsRequired();
        b.Property(x => x.LastError).HasMaxLength(500);
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
        b.Property(x => x.Attempts).HasDefaultValue((short)0);

        b.HasOne(x => x.Notification).WithMany(n => n.Deliveries)
            .HasForeignKey(x => x.NotificationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class PushDeviceConfiguration : IEntityTypeConfiguration<PushDevice>
{
    public void Configure(EntityTypeBuilder<PushDevice> b)
    {
        b.ToTable("push_devices", t =>
            t.HasCheckConstraint("ck_push_devices_platform", "platform IN ('android','ios','web')"));

        b.HasKey(x => x.Id);
        b.HasIndex(x => x.Token).IsUnique();
        b.HasIndex(x => x.UserId).HasFilter("is_active").HasDatabaseName("ix_push_devices_user");

        b.Property(x => x.Platform).HasMaxLength(10).IsRequired();
        b.Property(x => x.Token).IsRequired();
        b.Property(x => x.IsActive).HasDefaultValue(true).ValueGeneratedNever();
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class AuditLogEntryConfiguration : IEntityTypeConfiguration<AuditLogEntry>
{
    public void Configure(EntityTypeBuilder<AuditLogEntry> b)
    {
        b.ToTable("audit_log");
        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.EntityType, x.EntityId });

        b.Property(x => x.Action).HasMaxLength(60).IsRequired();
        b.Property(x => x.EntityType).HasMaxLength(60).IsRequired();
        b.Property(x => x.OccurredAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
        b.Property(x => x.IpAddress).HasColumnType("inet");
        b.Property(x => x.Details).HasColumnType("jsonb");

        b.HasOne<Club>().WithMany().HasForeignKey(x => x.ClubId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}