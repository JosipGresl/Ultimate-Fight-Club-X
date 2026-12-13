using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Api.Members;
using UfcX.Api.Notifications;
using UfcX.Core.Competitions;

namespace UfcX.Api.Competitions;

/// <summary>
/// The club's list of competitions. Signing up happens on Smoothcomp: a competition here carries a link to
/// its event page, and the club records who from the club takes part and how they did.
/// </summary>
public static class CompetitionEndpoints
{
    private const int MaxDescriptionLength = 2000;
    private const int MaxLocationLength = 200;

    public static void MapCompetitionEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/competitions", List);
        api.MapGet("/competitions/{id:long}", Get);
        api.MapPost("/competitions", Create);
        api.MapPut("/competitions/{id:long}", Update);
        api.MapPost("/competitions/{id:long}/publish", Publish);
        api.MapGet("/competitions/{id:long}/entries", ListEntries);
        api.MapPost("/competitions/{id:long}/entries", AddEntry);
        api.MapPut("/competitions/{id:long}/entries/{memberId:long}", UpdateEntry);
        api.MapGet("/members/{memberId:long}/competitions", MemberHistory);
    }

    private static CompetitionInfo ToInfo(Competition c, DateOnly today) => new(
        c.Id, c.Name, c.Location, c.StartsOn, c.EndsOn, c.RegistrationDeadline, c.Description, c.ExternalUrl,
        c.SportId, c.IsPublished, CompetitionRules.Phase(today, c.StartsOn, c.EndsOn, c.RegistrationDeadline).ToString());

    /// <summary>Staff see every competition of the club; everyone else only the published ones.</summary>
    private static IQueryable<Competition> VisibleCompetitions(UfcxDbContext db, ClaimsPrincipal user)
    {
        var clubId = user.GetClubId();
        var all = db.Competitions.Where(c => c.ClubId == clubId);
        return CompetitionAccess.CanManage(user.GetRoles()) ? all : all.Where(c => c.IsPublished);
    }

    private static Dictionary<string, string[]> ValidateSave(SaveCompetitionRequest r)
    {
        var errors = CompetitionRules.Validate(r.Name, r.StartsOn, r.EndsOn, r.RegistrationDeadline, r.ExternalUrl);
        if (r.Location is { Length: > MaxLocationLength })
            errors["location"] = [$"Najviše {MaxLocationLength} znakova."];
        if (r.Description is { Length: > MaxDescriptionLength })
            errors["description"] = [$"Najviše {MaxDescriptionLength} znakova."];
        return errors;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ----- competitions ---------------------------------------------------------------------

    private static async Task<IResult> List(
        UfcxDbContext db, ClaimsPrincipal user, TimeProvider time, bool includePast = false)
    {
        var today = await ClubClock.TodayAsync(db, user.GetClubId(), time);
        var query = VisibleCompetitions(db, user).AsNoTracking();
        if (!includePast) query = query.Where(c => (c.EndsOn ?? c.StartsOn) >= today);

        var items = await query.OrderBy(c => c.StartsOn).ThenBy(c => c.Id).ToListAsync();
        return Results.Ok(items.Select(c => ToInfo(c, today)).ToList());
    }

    private static async Task<IResult> Get(long id, UfcxDbContext db, ClaimsPrincipal user, TimeProvider time)
    {
        var competition = await VisibleCompetitions(db, user).AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (competition is null) return Results.NotFound();   // an unpublished one looks like it does not exist
        return Results.Ok(ToInfo(competition, await ClubClock.TodayAsync(db, user.GetClubId(), time)));
    }

    private static async Task<IResult> Create(
        SaveCompetitionRequest request, UfcxDbContext db, ClaimsPrincipal user, TimeProvider time)
    {
        if (!CompetitionAccess.CanManage(user.GetRoles())) return Results.Forbid();

        var errors = ValidateSave(request);
        var clubId = user.GetClubId();
        if (request.SportId is { } sportId && !await db.Sports.AnyAsync(s => s.Id == sportId && s.ClubId == clubId))
            errors["sportId"] = ["Nepoznat sport."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var competition = new Competition
        {
            ClubId = clubId, CreatedByUserId = user.GetUserId(), CreatedAt = time.GetUtcNow(), IsPublished = false
        };
        Apply(competition, request);
        db.Competitions.Add(competition);
        await db.SaveChangesAsync();

        var today = await ClubClock.TodayAsync(db, clubId, time);
        return Results.Created($"/api/competitions/{competition.Id}", ToInfo(competition, today));
    }

    private static async Task<IResult> Update(
        long id, SaveCompetitionRequest request, UfcxDbContext db, ClaimsPrincipal user, TimeProvider time)
    {
        if (!CompetitionAccess.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        var competition = await db.Competitions.FirstOrDefaultAsync(c => c.Id == id && c.ClubId == clubId);
        if (competition is null) return Results.NotFound();

        var errors = ValidateSave(request);
        if (request.SportId is { } sportId && !await db.Sports.AnyAsync(s => s.Id == sportId && s.ClubId == clubId))
            errors["sportId"] = ["Nepoznat sport."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        Apply(competition, request);
        await db.SaveChangesAsync();
        return Results.Ok(ToInfo(competition, await ClubClock.TodayAsync(db, clubId, time)));
    }

    private static void Apply(Competition c, SaveCompetitionRequest r)
    {
        c.Name = r.Name!.Trim();
        c.Location = Clean(r.Location);
        c.StartsOn = r.StartsOn;
        c.EndsOn = r.EndsOn;
        c.RegistrationDeadline = r.RegistrationDeadline;
        c.Description = Clean(r.Description);
        c.ExternalUrl = Clean(r.ExternalUrl);
        c.SportId = r.SportId;
    }

    /// <summary>
    /// Makes the competition visible to members and tells them about it: everyone with an account linked to an
    /// active member, or only the members who train the competition's sport if it has one. A second call changes nothing.
    /// </summary>
    private static async Task<IResult> Publish(
        long id, UfcxDbContext db, ClaimsPrincipal user, TimeProvider time, CancellationToken ct)
    {
        if (!CompetitionAccess.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        var competition = await db.Competitions.FirstOrDefaultAsync(c => c.Id == id && c.ClubId == clubId, ct);
        if (competition is null) return Results.NotFound();

        var today = await ClubClock.TodayAsync(db, clubId, time);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        competition.IsPublished = true;
        await db.SaveChangesAsync(ct);

        var members = db.Members.Where(m => m.ClubId == clubId && m.LeftOn == null && m.AnonymizedAt == null);
        if (competition.SportId is { } sportId)
            members = members.Where(m => m.GroupMemberships.Any(gm =>
                gm.JoinedOn <= today && (gm.LeftOn == null || gm.LeftOn >= today) && gm.Group.SportId == sportId));

        var recipients = await (
                from l in db.MemberUserLinks
                where l.ClubId == clubId
                join m in members on l.MemberId equals m.Id
                join u in db.AppUsers on l.UserId equals u.Id
                where u.IsActive
                select l.UserId)
            .Distinct().ToListAsync(ct);

        var where = string.IsNullOrWhiteSpace(competition.Location) ? "" : $", {competition.Location}";
        var body = $"{competition.Name} ({competition.StartsOn:dd.MM.yyyy.}{where})";
        foreach (var userId in recipients)
            await NotificationWriter.TryWriteAsync(
                db, clubId, userId, null, NotificationTypes.CompetitionPublished,
                "Novo natjecanje", body, competition.StartsOn, $"competition_published:comp-{competition.Id}", ct);

        await tx.CommitAsync(ct);
        return Results.Ok(ToInfo(competition, today));
    }

    // ----- entries --------------------------------------------------------------------------

    private static EntryInfo ToEntry(CompetitionEntry e, string memberName) =>
        new(e.MemberId, memberName, e.Status, e.Category, e.Placement, e.ResultNote);

    /// <summary>Only the members the person may see: a trainer's own groups, a member's own family.</summary>
    private static async Task<IResult> ListEntries(long id, UfcxDbContext db, ClaimsPrincipal user)
    {
        if (!await VisibleCompetitions(db, user).AnyAsync(c => c.Id == id)) return Results.NotFound();

        var clubId = user.GetClubId();
        var entries = await db.CompetitionEntries.AsNoTracking()
            .Where(e => e.ClubId == clubId && e.CompetitionId == id)
            .Join(MemberEndpoints.Visible(db, user), e => e.MemberId, m => m.Id, (e, m) => new { Entry = e, m.FullName })
            .OrderBy(x => x.FullName)
            .ToListAsync();

        return Results.Ok(entries.Select(x => ToEntry(x.Entry, x.FullName)).ToList());
    }

    private static async Task<IResult> AddEntry(
        long id, AddEntryRequest request, UfcxDbContext db, ClaimsPrincipal user, TimeProvider time)
    {
        if (!CompetitionAccess.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        if (!await db.Competitions.AnyAsync(c => c.Id == id && c.ClubId == clubId)) return Results.NotFound();

        // A member outside the person's scope looks like a member who does not exist.
        var member = await MemberEndpoints.Visible(db, user).AsNoTracking().FirstOrDefaultAsync(m => m.Id == request.MemberId);
        if (member is null) return Results.NotFound();
        if (member.LeftOn is not null) return Conflict("Član je otišao iz kluba.");

        var category = Clean(request.Category);
        if (category is { Length: > EntryRules.MaxCategoryLength })
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["category"] = [$"Najviše {EntryRules.MaxCategoryLength} znakova."] });

        if (await db.CompetitionEntries.AnyAsync(e => e.CompetitionId == id && e.MemberId == member.Id))
            return Conflict("Član je već na popisu za ovo natjecanje.");

        var entry = new CompetitionEntry
        {
            ClubId = clubId, CompetitionId = id, MemberId = member.Id,
            Status = EntryStatus.Registered, Category = category, CreatedAt = time.GetUtcNow()
        };
        db.CompetitionEntries.Add(entry);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict("Član je već na popisu za ovo natjecanje.");
        }

        return Results.Created($"/api/competitions/{id}/entries", ToEntry(entry, member.FullName));
    }

    private static async Task<IResult> UpdateEntry(
        long id, long memberId, UpdateEntryRequest request, UfcxDbContext db, ClaimsPrincipal user, TimeProvider time)
    {
        if (!CompetitionAccess.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        var competition = await db.Competitions.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.ClubId == clubId);
        if (competition is null) return Results.NotFound();

        var member = await MemberEndpoints.Visible(db, user).AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId);
        if (member is null) return Results.NotFound();

        var entry = await db.CompetitionEntries.FirstOrDefaultAsync(e => e.CompetitionId == id && e.MemberId == memberId);
        if (entry is null) return Results.NotFound();

        var today = await ClubClock.TodayAsync(db, clubId, time);
        var category = Clean(request.Category);
        var note = Clean(request.ResultNote);
        var errors = EntryRules.ValidateUpdate(request.Status, category, request.Placement, note, competition.StartsOn, today);
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        entry.Status = request.Status!;
        entry.Category = category;
        entry.Placement = request.Placement is { } p ? (short)p : null;
        entry.ResultNote = note;
        await db.SaveChangesAsync();

        return Results.Ok(ToEntry(entry, member.FullName));
    }

    /// <summary>A member's own history; members and guardians see only published competitions.</summary>
    private static async Task<IResult> MemberHistory(long memberId, UfcxDbContext db, ClaimsPrincipal user)
    {
        if (!await MemberEndpoints.Visible(db, user).AnyAsync(m => m.Id == memberId)) return Results.NotFound();

        var clubId = user.GetClubId();
        var query = from e in db.CompetitionEntries.AsNoTracking()
                    join c in db.Competitions.AsNoTracking() on e.CompetitionId equals c.Id
                    where e.ClubId == clubId && e.MemberId == memberId && c.ClubId == clubId
                    select new { Entry = e, Competition = c };
        if (!CompetitionAccess.CanManage(user.GetRoles()))
            query = query.Where(x => x.Competition.IsPublished);

        var rows = await query.OrderByDescending(x => x.Competition.StartsOn).ToListAsync();
        return Results.Ok(rows.Select(x => new MemberCompetitionInfo(
            x.Competition.Id, x.Competition.Name, x.Competition.StartsOn,
            x.Entry.Status, x.Entry.Category, x.Entry.Placement, x.Entry.ResultNote)).ToList());
    }

    private static IResult Conflict(string title) => Results.Problem(title: title, statusCode: StatusCodes.Status409Conflict);
}
