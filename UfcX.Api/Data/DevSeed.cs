using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Data;

/// <summary>
/// Creates a small fictional club with three accounts, so the app can be tried on a fresh database.
/// Everything here is made up (reserved .test names, no real people, no OIB). It only runs when
/// DevSeed:Enabled is set AND the environment is Development; Program.cs refuses to start otherwise,
/// because accounts with a published password must never exist on a real server.
/// </summary>
public static class DevSeed
{
    public const string ConfigKey = "DevSeed:Enabled";

    public const string Password = "Demo-lozinka-1";
    public const string AdminEmail = "admin@example.test";
    public const string TrainerEmail = "trener@example.test";
    public const string MemberEmail = "clan@example.test";
    public const string ClubName = "Demo klub";

    /// <summary>The text docs/database/demo-data.sql puts where a password hash belongs.</summary>
    private const string PlaceholderHashPrefix = "DEMO-";

    /// <summary>
    /// Applies the migrations, gives a real password to accounts that only have the placeholder from
    /// demo-data.sql, and adds the demo club if there is no demo admin yet. Returns false when nothing changed.
    /// </summary>
    public static async Task<bool> RunAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<UfcxDbContext>();
        var hasher = services.GetRequiredService<IPasswordHasher<AppUser>>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        await db.Database.MigrateAsync();

        // Accounts loaded from demo-data.sql cannot sign in (their "hash" is a placeholder); give them the demo password.
        var placeholders = await db.AppUsers.Where(u => u.PasswordHash.StartsWith(PlaceholderHashPrefix)).ToListAsync();
        foreach (var user in placeholders)
            user.PasswordHash = hasher.HashPassword(user, Password);
        if (placeholders.Count > 0)
            await db.SaveChangesAsync();

        if (await db.AppUsers.AnyAsync(u => u.Email == AdminEmail))
            return placeholders.Count > 0;

        await using var tx = await db.Database.BeginTransactionAsync();

        var club = new Club { Name = ClubName, Settings = new ClubSettings() };
        db.Clubs.Add(club);

        var admin = NewUser(hasher, AdminEmail, "Ana Demo (admin)");
        var trainer = NewUser(hasher, TrainerEmail, "Tomo Demo (trener)");
        var member = NewUser(hasher, MemberEmail, "Marko Demo (član)");
        db.AppUsers.AddRange(admin, trainer, member);

        var person = new Member
        {
            Club = club,
            FullName = "Marko Demo",
            DateOfBirth = today.AddYears(-25),
            JoinedOn = today.AddMonths(-3)
        };
        db.Members.Add(person);
        await db.SaveChangesAsync();

        db.ClubUserRoles.AddRange(
            new ClubUserRole { ClubId = club.Id, UserId = admin.Id, Role = ClubRoles.Admin },
            new ClubUserRole { ClubId = club.Id, UserId = trainer.Id, Role = ClubRoles.Trainer },
            new ClubUserRole { ClubId = club.Id, UserId = member.Id, Role = ClubRoles.Member });
        db.MemberUserLinks.Add(new MemberUserLink
        {
            ClubId = club.Id, MemberId = person.Id, UserId = member.Id, AccessAs = ClubRoles.Member
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }

    private static AppUser NewUser(IPasswordHasher<AppUser> hasher, string email, string displayName)
    {
        var user = new AppUser { Email = email, DisplayName = displayName, IsActive = true, EmailConfirmedAt = DateTimeOffset.UtcNow };
        user.PasswordHash = hasher.HashPassword(user, Password);
        return user;
    }
}
