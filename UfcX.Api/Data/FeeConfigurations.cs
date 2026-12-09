using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UfcX.Api.Domain;

namespace UfcX.Api.Data;

public class FeePlanConfiguration : IEntityTypeConfiguration<FeePlan>
{
    public void Configure(EntityTypeBuilder<FeePlan> b)
    {
        b.ToTable("fee_plans", t =>
        {
            t.HasCheckConstraint("ck_fee_plans_min_sports", "min_sports >= 1");
            t.HasCheckConstraint("ck_fee_plans_max_sports", "max_sports IS NULL OR max_sports >= min_sports");
            t.HasCheckConstraint("ck_fee_plans_amount", "amount > 0");
            t.HasCheckConstraint("ck_fee_plans_period_months", "period_months > 0");
            t.HasCheckConstraint("ck_fee_plans_valid_range", "valid_until IS NULL OR valid_until >= valid_from");
        });

        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.ClubId, x.Id });

        b.Property(x => x.Name).HasMaxLength(120).IsRequired();
        b.Property(x => x.Amount).HasColumnType("numeric(12,2)");
        b.Property(x => x.Currency).HasColumnType("character(3)").HasDefaultValue("EUR");
        b.Property(x => x.PeriodMonths).HasDefaultValue((short)1);

        b.HasOne<Club>().WithMany().HasForeignKey(x => x.ClubId).OnDelete(DeleteBehavior.Restrict);
        // The rule "no two plans for the same number of sports on the same day" is an
        // exclusion constraint added in the migration (SQL).
    }
}

public class MembershipPeriodConfiguration : IEntityTypeConfiguration<MembershipPeriod>
{
    public void Configure(EntityTypeBuilder<MembershipPeriod> b)
    {
        b.ToTable("membership_periods", t =>
        {
            t.HasCheckConstraint("ck_membership_periods_sports_count", "sports_count >= 1");
            t.HasCheckConstraint("ck_membership_periods_valid_range", "valid_until >= valid_from");
            t.HasCheckConstraint("ck_membership_periods_amount_due", "amount_due >= 0");
            t.HasCheckConstraint("ck_membership_periods_status", "status IN ('pending','paid','cancelled')");
        });

        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.ClubId, x.Id });
        // Target of the payments foreign key that forces payment amount = amount due.
        b.HasAlternateKey(x => new { x.ClubId, x.Id, x.AmountDue, x.Currency });
        b.HasIndex(x => new { x.MemberId, x.ValidUntil }).HasFilter("status = 'paid'");

        b.Property(x => x.AmountDue).HasColumnType("numeric(12,2)");
        b.Property(x => x.Currency).HasColumnType("character(3)").HasDefaultValue("EUR");
        b.Property(x => x.Status).HasMaxLength(10).HasDefaultValue(PeriodStatus.Pending).IsRequired();
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        b.HasOne(x => x.Member).WithMany()
            .HasForeignKey(x => new { x.ClubId, x.MemberId })
            .HasPrincipalKey(m => new { m.ClubId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne(x => x.Plan).WithMany()
            .HasForeignKey(x => new { x.ClubId, x.PlanId })
            .HasPrincipalKey(p => new { p.ClubId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        // The rule "non-cancelled periods of one member never overlap" is an exclusion
        // constraint added in the migration (SQL).
    }
}

public class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.ToTable("payments", t =>
        {
            t.HasCheckConstraint("ck_payments_amount", "amount > 0");
            t.HasCheckConstraint("ck_payments_method", "method IN ('card','cash','bank_transfer')");
            t.HasCheckConstraint("ck_payments_status", "status IN ('pending','succeeded','failed','cancelled','refunded')");
            t.HasCheckConstraint("ck_payments_card_needs_provider", "method <> 'card' OR provider IS NOT NULL");
            t.HasCheckConstraint("ck_payments_cash_needs_recorder", "method <> 'cash' OR recorded_by_user_id IS NOT NULL");
            t.HasCheckConstraint("ck_payments_paid_needs_time", "status NOT IN ('succeeded','refunded') OR paid_at IS NOT NULL");
        });

        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.Provider, x.ProviderPaymentId }).IsUnique();
        // A period has at most one pending or succeeded payment; failed attempts stay as rows.
        b.HasIndex(x => x.MembershipPeriodId).IsUnique()
            .HasFilter("status IN ('pending','succeeded')")
            .HasDatabaseName("ux_payments_one_open_per_period");

        b.Property(x => x.Amount).HasColumnType("numeric(12,2)");
        b.Property(x => x.Currency).HasColumnType("character(3)").HasDefaultValue("EUR");
        b.Property(x => x.Method).HasMaxLength(20).IsRequired();
        b.Property(x => x.Provider).HasMaxLength(30);
        b.Property(x => x.ProviderPaymentId).HasMaxLength(200);
        b.Property(x => x.Status).HasMaxLength(12).HasDefaultValue(PaymentStatus.Pending).IsRequired();
        b.Property(x => x.FailureReason).HasMaxLength(300);
        b.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.PayerUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.RecordedByUserId).OnDelete(DeleteBehavior.Restrict);
        // The foreign key (club_id, membership_period_id, amount, currency) -> membership_periods,
        // which forces a payment to be exactly the amount due, is added in the migration (SQL).
    }
}

public class PaymentProviderEventConfiguration : IEntityTypeConfiguration<PaymentProviderEvent>
{
    public void Configure(EntityTypeBuilder<PaymentProviderEvent> b)
    {
        b.ToTable("payment_provider_events");
        b.HasKey(x => x.Id);
        // The same event delivered twice is processed once.
        b.HasIndex(x => new { x.Provider, x.EventId }).IsUnique();

        b.Property(x => x.Provider).HasMaxLength(30).IsRequired();
        b.Property(x => x.EventId).HasMaxLength(200).IsRequired();
        b.Property(x => x.EventType).HasMaxLength(100).IsRequired();
        b.Property(x => x.Payload).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.ReceivedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        b.HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
    }
}