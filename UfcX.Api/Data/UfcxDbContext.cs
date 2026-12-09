using Microsoft.EntityFrameworkCore;
using UfcX.Api.Domain;

namespace UfcX.Api.Data;

public class UfcxDbContext(DbContextOptions<UfcxDbContext> options) : DbContext(options)
{
    public DbSet<Club> Clubs => Set<Club>();
    public DbSet<ClubSettings> ClubSettings => Set<ClubSettings>();
    public DbSet<Sport> Sports => Set<Sport>();
    public DbSet<TrainingGroup> TrainingGroups => Set<TrainingGroup>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<GroupMembership> GroupMemberships => Set<GroupMembership>();
    public DbSet<AppUser> AppUsers => Set<AppUser>();
    public DbSet<ClubUserRole> ClubUserRoles => Set<ClubUserRole>();
    public DbSet<GroupTrainer> GroupTrainers => Set<GroupTrainer>();
    public DbSet<MemberUserLink> MemberUserLinks => Set<MemberUserLink>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<TrainingSession> TrainingSessions => Set<TrainingSession>();
    public DbSet<Attendance> Attendance => Set<Attendance>();
    public DbSet<FeePlan> FeePlans => Set<FeePlan>();
    public DbSet<MembershipPeriod> MembershipPeriods => Set<MembershipPeriod>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentProviderEvent> PaymentProviderEvents => Set<PaymentProviderEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(UfcxDbContext).Assembly);
    }
}