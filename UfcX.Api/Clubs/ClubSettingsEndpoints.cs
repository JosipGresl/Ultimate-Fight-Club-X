using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Audit;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Core.Auth;
using UfcX.Core.Clubs;

namespace UfcX.Api.Clubs;

/// <summary>The club's own settings. Only an admin reads or changes them.</summary>
public static class ClubSettingsEndpoints
{
    public static void MapClubSettingsEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/club/settings").RequireAuthorization();
        api.MapGet("", Get);
        api.MapPut("", Put);
    }

    private static bool IsAdmin(ClaimsPrincipal user) => user.GetRoles().Contains(ClubRoles.Admin);

    private static ClubSettingsInfo ToInfo(ClubSettings s) =>
        new(s.Timezone, s.Currency, s.MedicalValidityMonths,
            s.MembershipReminderDays.Select(d => (int)d).ToArray(),
            s.MedicalReminderDays.Select(d => (int)d).ToArray());

    /// <summary>A club made without a settings row works with the defaults, so that is what it shows.</summary>
    private static async Task<IResult> Get(UfcxDbContext db, ClaimsPrincipal user)
    {
        if (!IsAdmin(user)) return Results.Forbid();

        var clubId = user.GetClubId();
        var settings = await db.ClubSettings.AsNoTracking().FirstOrDefaultAsync(s => s.ClubId == clubId);
        return Results.Ok(ToInfo(settings ?? new ClubSettings { ClubId = clubId }));
    }

    /// <summary>
    /// Changes the time zone, the validity of the medical exam and the reminder days. The currency is shown but not
    /// changed here: plans and payments keep their own currency, and mixing two would break the money figures.
    /// </summary>
    private static async Task<IResult> Put(
        ClubSettingsRequest request, UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time)
    {
        if (!IsAdmin(user)) return Results.Forbid();

        if (!ClubSettingsRules.TryClean(request.Timezone, request.MedicalValidityMonths,
                request.MembershipReminderDays, request.MedicalReminderDays, out var clean, out var problem))
            return Results.ValidationProblem(new Dictionary<string, string[]> { [problem!.Field] = [problem.Message] });

        var clubId = user.GetClubId();
        var settings = await db.ClubSettings.FirstOrDefaultAsync(s => s.ClubId == clubId);
        if (settings is null)
        {
            settings = new ClubSettings { ClubId = clubId };
            db.ClubSettings.Add(settings);
        }

        settings.Timezone = clean!.Timezone;
        settings.MedicalValidityMonths = (short)clean.MedicalValidityMonths;
        settings.MembershipReminderDays = clean.MembershipReminderDays;
        settings.MedicalReminderDays = clean.MedicalReminderDays;
        db.Audit(http, user, time, "settings.update", "club", clubId);
        await db.SaveChangesAsync();

        return Results.Ok(ToInfo(settings));
    }
}
