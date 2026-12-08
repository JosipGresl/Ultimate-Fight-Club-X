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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(UfcxDbContext).Assembly);
    }
}