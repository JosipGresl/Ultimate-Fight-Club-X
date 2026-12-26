using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ultimate_Fight_Club_X.Helpers;
using UfcX.Api.Audit;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Members;

public static class MemberEndpoints
{
    public static void MapMemberEndpoints(this IEndpointRouteBuilder app)
    {
        var members = app.MapGroup("/api/members").RequireAuthorization();
        members.MapGet("/", List);
        members.MapGet("/{id:long}", Get);
        members.MapPost("/", Create);
        members.MapPut("/{id:long}", Update);
        members.MapPost("/{id:long}/leave", Leave);
        members.MapPost("/{id:long}/rejoin", Rejoin);
    }

    /// <summary>
    /// The members this account may see. Everything below goes through here, so a member outside
    /// the scope looks the same as one that does not exist (404, never 403).
    /// </summary>
    internal static IQueryable<Member> Visible(UfcxDbContext db, ClaimsPrincipal user)
    {
        var clubId = user.GetClubId();
        var userId = user.GetUserId();
        var all = db.Members.Where(m => m.ClubId == clubId);
        var links = MemberLinks.Active(db, clubId);

        return MemberAccess.ScopeFor(user.GetRoles()) switch
        {
            MemberScope.AllInClub => all,
            MemberScope.TrainedGroups => all.Where(m => m.LeftOn == null && m.GroupMemberships.Any(gm =>
                gm.LeftOn == null &&
                db.GroupTrainers.Any(t => t.ClubId == clubId && t.UserId == userId && t.GroupId == gm.GroupId))),
            MemberScope.LinkedOnly => all.Where(m =>
                links.Any(l => l.UserId == userId && l.MemberId == m.Id)),
            _ => all.Where(_ => false)
        };
    }

    private static async Task<IResult> List(UfcxDbContext db, ClaimsPrincipal user, bool includeLeft = false)
    {
        var query = Visible(db, user);
        if (!includeLeft) query = query.Where(m => m.LeftOn == null);

        var items = await query.OrderBy(m => m.FullName)
            .Select(m => new MemberSummary(m.Id, m.FullName, m.DateOfBirth, m.JoinedOn, m.LeftOn, m.MembershipCategory))
            .ToListAsync();
        return Results.Ok(items);
    }

    private static async Task<IResult> Get(long id, UfcxDbContext db, ClaimsPrincipal user)
    {
        var member = await Visible(db, user).AsNoTracking().FirstOrDefaultAsync(m => m.Id == id);
        return member is null ? Results.NotFound() : Results.Ok(ToDetail(member, user));
    }

    private static MemberDetail ToDetail(Member m, ClaimsPrincipal user) =>
        new(m.Id, m.FullName, m.DateOfBirth, m.JoinedOn, m.LeftOn, m.MembershipCategory,
            MemberAccess.CanSeeOib(user.GetRoles()) ? m.Oib : null, m.AnonymizedAt is not null);

    private static Dictionary<string, string[]> Validate(SaveMemberRequest r, DateOnly today)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(r.FullName) || r.FullName.Trim().Length > 200)
            errors["fullName"] = ["Ime je obavezno (najviše 200 znakova)."];
        if (r.DateOfBirth > today || r.DateOfBirth < today.AddYears(-120))
            errors["dateOfBirth"] = ["Neispravan datum rođenja."];
        if (!string.IsNullOrEmpty(r.Oib) && !OibValidator.IsValid(r.Oib))
            errors["oib"] = ["Neispravan OIB."];
        if (r.MembershipCategory is { Length: > 80 })
            errors["membershipCategory"] = ["Najviše 80 znakova."];
        return errors;
    }

    private static IResult OibTaken() =>
        Results.Problem(title: "Član s ovim OIB-om već postoji.", statusCode: StatusCodes.Status409Conflict);

    private static async Task<IResult> Create(
        SaveMemberRequest request, UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time)
    {
        if (!MemberAccess.CanManage(user.GetRoles())) return Results.Forbid();

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var errors = Validate(request, today);
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var clubId = user.GetClubId();
        var member = new Member
        {
            ClubId = clubId,
            FullName = request.FullName.Trim(),
            DateOfBirth = request.DateOfBirth,
            Oib = string.IsNullOrEmpty(request.Oib) ? null : request.Oib,
            JoinedOn = request.JoinedOn ?? await ClubClock.TodayAsync(db, clubId, time),
            MembershipCategory = request.MembershipCategory
        };
        await using var tx = await db.Database.BeginTransactionAsync();
        db.Members.Add(member);

        try
        {
            await db.SaveChangesAsync();   // the audit line needs the id
            db.Audit(http, user, time, "member.create", "member", member.Id);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return OibTaken(); }

        return Results.Created($"/api/members/{member.Id}", ToDetail(member, user));
    }

    private static async Task<IResult> Update(
        long id, SaveMemberRequest request, UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time)
    {
        if (!MemberAccess.CanManage(user.GetRoles())) return Results.Forbid();

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var errors = Validate(request, today);
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var clubId = user.GetClubId();
        var member = await db.Members.FirstOrDefaultAsync(m => m.Id == id && m.ClubId == clubId);
        if (member is null) return Results.NotFound();
        if (member.AnonymizedAt is not null)
            return Results.Problem(title: "Podaci člana su anonimizirani i ne mogu se uređivati.", statusCode: StatusCodes.Status409Conflict);

        member.FullName = request.FullName.Trim();
        member.DateOfBirth = request.DateOfBirth;
        member.Oib = string.IsNullOrEmpty(request.Oib) ? null : request.Oib;
        member.MembershipCategory = request.MembershipCategory;
        if (request.JoinedOn is { } joined)
        {
            if (member.LeftOn is { } left && left < joined)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["joinedOn"] = ["Datum učlanjenja ne može biti nakon datuma odlaska."] });
            member.JoinedOn = joined;
        }
        db.Audit(http, user, time, "member.update", "member", member.Id);

        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return OibTaken(); }

        return Results.Ok(ToDetail(member, user));
    }

    private static async Task<IResult> Leave(
        long id, LeaveRequest? request, UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time)
    {
        if (!MemberAccess.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        var member = await db.Members.FirstOrDefaultAsync(m => m.Id == id && m.ClubId == clubId);
        if (member is null) return Results.NotFound();
        if (member.LeftOn is not null)
            return Results.Problem(title: "Član je već otišao.", statusCode: StatusCodes.Status409Conflict);

        // Today as the club sees it: near midnight UTC is a day behind (or ahead) and a member created today could not be ended.
        var leftOn = request?.LeftOn ?? await ClubClock.TodayAsync(db, clubId, time);
        if (leftOn < member.JoinedOn)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["leftOn"] = ["Datum odlaska ne može biti prije učlanjenja."] });

        member.LeftOn = leftOn;

        // Leaving the club also closes the groups, so a trainer no longer sees the member. A group joined after the
        // given day ends on the day it was joined: the database does not allow an end before the start.
        var openGroups = await db.GroupMemberships
            .Where(gm => gm.ClubId == clubId && gm.MemberId == id && gm.LeftOn == null).ToListAsync();
        foreach (var gm in openGroups)
            gm.LeftOn = leftOn < gm.JoinedOn ? gm.JoinedOn : leftOn;

        db.Audit(http, user, time, "member.leave", "member", member.Id);
        await db.SaveChangesAsync();
        return Results.Ok(ToDetail(member, user));
    }

    /// <summary>
    /// Brings a former member back: the end date is cleared and the original join date stays. Groups the member
    /// left stay closed (the admin adds them again). Nothing is done for a member whose data was anonymized.
    /// </summary>
    private static async Task<IResult> Rejoin(
        long id, UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time)
    {
        if (!MemberAccess.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        var member = await db.Members.FirstOrDefaultAsync(m => m.Id == id && m.ClubId == clubId);
        if (member is null) return Results.NotFound();
        if (member.AnonymizedAt is not null)
            return Results.Problem(title: "Podaci člana su anonimizirani pa se član ne može vratiti.", statusCode: StatusCodes.Status409Conflict);
        if (member.LeftOn is null)
            return Results.Problem(title: "Član nije otišao iz kluba.", statusCode: StatusCodes.Status409Conflict);

        member.LeftOn = null;
        db.Audit(http, user, time, "member.rejoin", "member", member.Id);
        await db.SaveChangesAsync();

        return Results.Ok(ToDetail(member, user));
    }
}
