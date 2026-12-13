using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>
/// Starts a real PostgreSQL in Docker, applies the EF migrations (so the migrations are
/// tested too) and hosts the API in memory. One instance is shared by the tests of a class.
/// </summary>
public class ApiFixture : WebApplicationFactory<Program>
{
    public const string AdminEmail = "admin@test.example";
    public const string AdminPassword = "correct-horse-battery";

    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "ufcx-tests-" + Guid.NewGuid().ToString("N"));
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16").Build();

    /// <summary>The secret the fake payment provider signs its webhooks with; the tests sign with the same one.</summary>
    public const string WebhookSecret = "test-webhook-secret-for-integration-tests";

    public long ClubId { get; private set; }
    public long AdminUserId { get; private set; }

    public ApiFixture()
    {
        _postgres.StartAsync().GetAwaiter().GetResult();

        // Program.cs reads its configuration while the host is being built, so the values are
        // supplied as environment variables before the host is created.
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", _postgres.GetConnectionString());
        Environment.SetEnvironmentVariable("Storage__Root", _storageRoot);
        Environment.SetEnvironmentVariable("Jwt__SigningKey", "test-signing-key-for-integration-tests-only-0123456789");
        Environment.SetEnvironmentVariable("RateLimiting__AuthPermitsPerMinute", "10000");
        Environment.SetEnvironmentVariable("Payments__Provider", "fake");
        Environment.SetEnvironmentVariable("Payments__WebhookSecret", WebhookSecret);

        using var scope = Services.CreateScope();   // creates the host
        var db = scope.ServiceProvider.GetRequiredService<UfcxDbContext>();
        db.Database.MigrateAsync().GetAwaiter().GetResult();

        var club = new Club { Name = "Test club" };
        db.Clubs.Add(club);
        db.SaveChangesAsync().GetAwaiter().GetResult();
        ClubId = club.Id;

        AdminUserId = AddUserAsync(AdminEmail, AdminPassword, ClubRoles.Admin).GetAwaiter().GetResult();
    }

    /// <summary>Runs something against the database, outside the API.</summary>
    public async Task<T> WithDbAsync<T>(Func<UfcxDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<UfcxDbContext>());
    }

    public async Task WithDbAsync(Func<UfcxDbContext, Task> action)
    {
        using var scope = Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<UfcxDbContext>());
    }

    /// <summary>Creates an account directly in the database. A null role leaves it without a club.</summary>
    public Task<long> AddUserAsync(string email, string password, string? role, bool isActive = true) =>
        AddUserInClubAsync(email, password, role, ClubId, isActive);

    /// <summary>Like AddUserAsync, but the role is given in a specific club.</summary>
    public async Task<long> AddUserInClubAsync(string email, string password, string? role, long clubId, bool isActive = true)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UfcxDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>();

        var user = new AppUser { Email = email, DisplayName = email, IsActive = isActive };
        user.PasswordHash = hasher.HashPassword(user, password);
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();

        if (role is not null)
        {
            db.ClubUserRoles.Add(new ClubUserRole { ClubId = clubId, UserId = user.Id, Role = role });
            await db.SaveChangesAsync();
        }

        return user.Id;
    }

    public async Task<long> AddMemberAsync(string fullName, DateOnly dateOfBirth)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UfcxDbContext>();

        var member = new Member
        {
            ClubId = ClubId,
            FullName = fullName,
            DateOfBirth = dateOfBirth,
            JoinedOn = DateOnly.FromDateTime(DateTime.UtcNow)
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        return member.Id;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _postgres.DisposeAsync().AsTask().GetAwaiter().GetResult();
            try { if (Directory.Exists(_storageRoot)) Directory.Delete(_storageRoot, recursive: true); } catch (IOException) { }
        }
    }
}
