using System.Net.Mail;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Setup;

/// <summary>
/// Things only the person with access to the server may do, run as a command instead of over the network:
///   dotnet UfcX.Api.dll migrate
///   dotnet UfcX.Api.dll create-admin --email ana@klub.hr --name "Ana Horvat" --club "Ultimate Fight Club X"
///   dotnet UfcX.Api.dll reset-admin --email ana@klub.hr
/// There is no web page for the first admin on purpose: until it was used, anyone could have used it.
/// </summary>
public static class AdminCommands
{
    private static readonly string[] Names = ["migrate", "create-admin", "reset-admin"];

    public static bool IsCommand(string[] args) => args.Length > 0 && Names.Contains(args[0]);

    /// <summary>Runs the command and returns the exit code: 0 when it worked, 1 when it did not.</summary>
    public static async Task<int> RunAsync(string[] args, IServiceProvider services, TextWriter output)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UfcxDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>();

        switch (args[0])
        {
            case "migrate":
                await db.Database.MigrateAsync();
                await output.WriteLineAsync("Baza je na zadnjoj verziji.");
                return 0;
            case "create-admin":
                return await CreateAdminAsync(Option(args, "email"), Option(args, "name"), Option(args, "club"), db, hasher, output);
            default:
                return await ResetAdminAsync(Option(args, "email"), db, hasher, output);
        }
    }

    /// <summary>The value after --name, or null.</summary>
    public static string? Option(string[] args, string name)
    {
        var index = Array.IndexOf(args, "--" + name);
        if (index < 0 || index + 1 >= args.Length || args[index + 1].StartsWith("--")) return null;
        var value = args[index + 1].Trim();
        return value.Length == 0 ? null : value;
    }

    private static async Task<int> CreateAdminAsync(
        string? email, string? name, string? clubName, UfcxDbContext db, IPasswordHasher<AppUser> hasher, TextWriter output)
    {
        if (email is null || name is null || clubName is null)
            return await FailAsync(output, "Potrebno je: create-admin --email <e-pošta> --name \"<ime>\" --club \"<naziv kluba>\"");
        if (!MailAddress.TryCreate(email, out var address) || address.Address != email || email.Length > 320)
            return await FailAsync(output, "Neispravna e-pošta.");
        if (name.Length > 200 || clubName.Length > 200)
            return await FailAsync(output, "Ime i naziv kluba smiju imati najviše 200 znakova.");

        // Only for the very first admin. The next ones are invited in the app, where it is written to the audit log.
        if (await db.ClubUserRoles.AnyAsync(r => r.Role == ClubRoles.Admin))
            return await FailAsync(output, "Administrator već postoji. Nove administratore pozovi iz aplikacije, a za izgubljenu lozinku koristi reset-admin.");
        var lower = email.ToLower();
        if (await db.AppUsers.AnyAsync(u => u.Email.ToLower() == lower))
            return await FailAsync(output, "Račun s ovom e-poštom već postoji.");

        await using var tx = await db.Database.BeginTransactionAsync();

        var club = await db.Clubs.FirstOrDefaultAsync(c => c.Name == clubName);
        if (club is null)
        {
            club = new Club { Name = clubName, Settings = new ClubSettings() };
            db.Clubs.Add(club);
        }
        var (user, password) = NewAccount(email, name, hasher);
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        db.ClubUserRoles.Add(new ClubUserRole { ClubId = club.Id, UserId = user.Id, Role = ClubRoles.Admin });
        await db.SaveChangesAsync();
        await tx.CommitAsync();

        await ShowAsync(output, $"Klub \"{club.Name}\" i administrator {email} su napravljeni.", password);
        return 0;
    }

    /// <summary>For an admin who lost the password. Other admins cannot do it for them in the app (that would be a takeover).</summary>
    private static async Task<int> ResetAdminAsync(string? email, UfcxDbContext db, IPasswordHasher<AppUser> hasher, TextWriter output)
    {
        if (email is null) return await FailAsync(output, "Potrebno je: reset-admin --email <e-pošta>");

        var lower = email.ToLower();
        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Email.ToLower() == lower);
        var clubIds = user is null ? [] : await db.ClubUserRoles
            .Where(r => r.UserId == user.Id && r.Role == ClubRoles.Admin).Select(r => r.ClubId).ToListAsync();
        if (user is null || clubIds.Count == 0) return await FailAsync(output, "Nema administratora s ovom e-poštom.");

        var password = TemporaryPasswords.Generate();
        user.PasswordHash = hasher.HashPassword(user, password);
        user.MustChangePassword = true;
        user.IsActive = true;
        user.TokenVersion++;

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.RefreshTokens.Where(t => t.UserId == user.Id).ExecuteDeleteAsync();
        foreach (var clubId in clubIds)
            db.AuditLog.Add(new AuditLogEntry
            {
                ClubId = clubId, UserId = null, Action = "user.password_reset", EntityType = "user", EntityId = user.Id,
                OccurredAt = DateTimeOffset.UtcNow
            });
        await db.SaveChangesAsync();
        await tx.CommitAsync();

        await ShowAsync(output, $"Administrator {user.Email} ima novu lozinku i odjavljen je sa svih uređaja.", password);
        return 0;
    }

    private static (AppUser User, string Password) NewAccount(string email, string name, IPasswordHasher<AppUser> hasher)
    {
        var password = TemporaryPasswords.Generate();
        var user = new AppUser { Email = email, DisplayName = name, IsActive = true, MustChangePassword = true };
        user.PasswordHash = hasher.HashPassword(user, password);
        return (user, password);
    }

    private static async Task ShowAsync(TextWriter output, string message, string password)
    {
        await output.WriteLineAsync(message);
        await output.WriteLineAsync($"Privremena lozinka: {password}");
        await output.WriteLineAsync("Prikazuje se samo sada. Kod prve prijave aplikacija traži da je promijeniš.");
    }

    private static async Task<int> FailAsync(TextWriter output, string message)
    {
        await output.WriteLineAsync(message);
        return 1;
    }
}
