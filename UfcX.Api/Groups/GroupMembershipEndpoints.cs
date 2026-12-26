using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using UfcX.Api.Audit;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Api.Members;
using UfcX.Core.Auth;

namespace UfcX.Api.Groups;

/// <summary>
/// Sports, who is in which group, and who trains which group. Admins change these; trainers only look,
/// and only at the groups they run.
/// </summary>
public static class GroupMembershipEndpoints
{
    public static void MapGroupMembershipEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/sports", ListSports);
        api.MapPost("/sports", CreateSport);
        api.MapPut("/sports/{sportId:long}", UpdateSport);
        api.MapGet("/trainers", ListTrainers);

        api.MapGet("/groups/{groupId:long}/members", ListGroupMembers);
        api.MapPost("/groups/{groupId:long}/members", JoinGroup);
        api.MapPost("/groups/{groupId:long}/members/{memberId:long}/leave", LeaveGroup);

        api.MapGet("/groups/{groupId:long}/trainers", ListGroupTrainers);
        api.MapPut("/groups/{groupId:long}/trainers/{userId:long}", AddTrainer);
        api.MapDelete("/groups/{groupId:long}/trainers/{userId:long}", RemoveTrainer);

        api.MapGet("/members/{memberId:long}/groups", MemberGroups);
    }

    private static IResult Problem(string title, int status) => Results.Problem(title: title, statusCode: status);

    private static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    /// <summary>
    /// A group the account may look at: any group for an admin, only their own for a trainer.
    /// Anything else looks like a group that does not exist.
    /// </summary>
    private static async Task<TrainingGroup?> ViewableGroupAsync(UfcxDbContext db, ClaimsPrincipal user, long groupId)
    {
        var clubId = user.GetClubId();
        var roles = user.GetRoles();
        var group = await db.TrainingGroups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == groupId && g.ClubId == clubId);
        if (group is null) return null;

        if (roles.Contains(ClubRoles.Admin)) return group;

        var userId = user.GetUserId();
        var trains = roles.Contains(ClubRoles.Trainer) &&
            await db.GroupTrainers.AnyAsync(t => t.ClubId == clubId && t.GroupId == groupId && t.UserId == userId);
        return trains ? group : null;
    }

    // ----- sports ---------------------------------------------------------------------------

    private static async Task<IResult> ListSports(UfcxDbContext db, ClaimsPrincipal user)
    {
        if (!GroupMembershipRules.CanView(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        var sports = await db.Sports.AsNoTracking().Where(s => s.ClubId == clubId)
            .OrderBy(s => s.Name)
            .Select(s => new SportInfo(s.Id, s.Name, s.IsActive))
            .ToListAsync();
        return Results.Ok(sports);
    }

    private static async Task<IResult> CreateSport(CreateSportRequest request, UfcxDbContext db, ClaimsPrincipal user)
    {
        if (!GroupMembershipRules.CanManage(user.GetRoles())) return Results.Forbid();

        var nameError = GroupMembershipRules.ValidateSportName(request.Name);
        if (nameError is not null) return Invalid("name", nameError);

        var sport = new Sport { ClubId = user.GetClubId(), Name = request.Name!.Trim() };
        db.Sports.Add(sport);

        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Problem("Sport s tim nazivom već postoji.", StatusCodes.Status409Conflict); }

        return Results.Created($"/api/sports/{sport.Id}", new SportInfo(sport.Id, sport.Name, sport.IsActive));
    }

    /// <summary>Renames a sport or switches it off and on. A sport with active groups cannot be switched off.</summary>
    private static async Task<IResult> UpdateSport(
        long sportId, UpdateSportRequest request, UfcxDbContext db, ClaimsPrincipal user, HttpContext http, TimeProvider time)
    {
        if (!GroupMembershipRules.CanManage(user.GetRoles())) return Results.Forbid();

        var nameError = GroupMembershipRules.ValidateSportName(request.Name);
        if (nameError is not null) return Invalid("name", nameError);
        if (request.IsActive is not { } isActive) return Invalid("isActive", "Upiši je li sport aktivan.");

        var clubId = user.GetClubId();
        var sport = await db.Sports.FirstOrDefaultAsync(s => s.Id == sportId && s.ClubId == clubId);
        if (sport is null) return Results.NotFound();

        if (!isActive && sport.IsActive &&
            await db.TrainingGroups.AnyAsync(g => g.ClubId == clubId && g.SportId == sportId && g.IsActive))
            return Problem("Sport ima aktivne grupe. Prvo deaktiviraj njegove grupe.", StatusCodes.Status409Conflict);

        sport.Name = request.Name!.Trim();
        sport.IsActive = isActive;
        db.AuditLog.Add(new AuditLogEntry
        {
            ClubId = clubId, UserId = user.GetUserId(), Action = "sport.update", EntityType = "sport",
            EntityId = sport.Id, OccurredAt = time.GetUtcNow(), IpAddress = http.Connection.RemoteIpAddress
        });

        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Problem("Sport s tim nazivom već postoji.", StatusCodes.Status409Conflict); }

        return Results.Ok(new SportInfo(sport.Id, sport.Name, sport.IsActive));
    }

    // ----- members of a group -----------------------------------------------------------------

    private static async Task<IResult> ListGroupMembers(
        long groupId, UfcxDbContext db, ClaimsPrincipal user, bool includeLeft = false)
    {
        if (!GroupMembershipRules.CanView(user.GetRoles())) return Results.Forbid();
        if (await ViewableGroupAsync(db, user, groupId) is null) return Results.NotFound();

        var clubId = user.GetClubId();
        var query = db.GroupMemberships.AsNoTracking().Where(gm => gm.ClubId == clubId && gm.GroupId == groupId);
        if (!includeLeft) query = query.Where(gm => gm.LeftOn == null);

        var rows = await query.OrderBy(gm => gm.Member.FullName).ThenBy(gm => gm.JoinedOn)
            .Select(gm => new GroupMemberInfo(gm.MemberId, gm.Member.FullName, gm.JoinedOn, gm.LeftOn))
            .ToListAsync();
        return Results.Ok(rows);
    }

    private static async Task<IResult> JoinGroup(
        long groupId, JoinGroupRequest request, UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time)
    {
        if (!GroupMembershipRules.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        var group = await db.TrainingGroups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == groupId && g.ClubId == clubId);
        if (group is null) return Results.NotFound();
        if (!group.IsActive) return Invalid("groupId", "Grupa više nije aktivna.");

        var member = await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == request.MemberId && m.ClubId == clubId);
        if (member is null) return Invalid("memberId", "Član ne postoji.");
        if (member.LeftOn is not null) return Invalid("memberId", "Član je napustio klub.");

        var today = await ClubClock.TodayAsync(db, clubId, time);
        var joinedOn = request.JoinedOn ?? today;
        var dateError = GroupMembershipRules.ValidateJoin(joinedOn, today);
        if (dateError is not null) return Invalid("joinedOn", dateError);

        if (await db.GroupMemberships.AnyAsync(gm => gm.GroupId == groupId && gm.MemberId == member.Id && gm.LeftOn == null))
            return Problem("Član je već u ovoj grupi.", StatusCodes.Status409Conflict);

        db.GroupMemberships.Add(new GroupMembership { ClubId = clubId, GroupId = groupId, MemberId = member.Id, JoinedOn = joinedOn });
        db.Audit(http, user, time, "member.group_join", "member", member.Id);

        // The database also allows only one open membership per member and group, in case two requests race.
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Problem("Član je već u ovoj grupi.", StatusCodes.Status409Conflict); }

        return Results.Created($"/api/groups/{groupId}/members",
            new GroupMemberInfo(member.Id, member.FullName, joinedOn, null));
    }

    private static async Task<IResult> LeaveGroup(
        long groupId, long memberId, LeaveGroupRequest? request, UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time)
    {
        if (!GroupMembershipRules.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        var membership = await db.GroupMemberships.FirstOrDefaultAsync(gm =>
            gm.ClubId == clubId && gm.GroupId == groupId && gm.MemberId == memberId && gm.LeftOn == null);
        if (membership is null) return Results.NotFound();

        var today = await ClubClock.TodayAsync(db, clubId, time);
        var leftOn = request?.LeftOn ?? today;
        var dateError = GroupMembershipRules.ValidateLeave(membership.JoinedOn, leftOn, today);
        if (dateError is not null) return Invalid("leftOn", dateError);

        membership.LeftOn = leftOn;
        db.Audit(http, user, time, "member.group_leave", "member", memberId);
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    // ----- trainers -----------------------------------------------------------------------------

    private static async Task<IResult> ListTrainers(UfcxDbContext db, ClaimsPrincipal user)
    {
        if (!GroupMembershipRules.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        var trainers = await db.ClubUserRoles.AsNoTracking()
            .Where(r => r.ClubId == clubId && r.Role == ClubRoles.Trainer)
            .OrderBy(r => r.User.DisplayName)
            .Select(r => new TrainerInfo(r.UserId, r.User.DisplayName, r.User.Email))
            .ToListAsync();
        return Results.Ok(trainers);
    }

    private static async Task<IResult> ListGroupTrainers(long groupId, UfcxDbContext db, ClaimsPrincipal user)
    {
        if (!GroupMembershipRules.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        if (!await db.TrainingGroups.AnyAsync(g => g.Id == groupId && g.ClubId == clubId)) return Results.NotFound();

        var trainers = await db.ClubUserRoles.AsNoTracking()
            .Where(r => r.ClubId == clubId && r.Role == ClubRoles.Trainer &&
                        db.GroupTrainers.Any(t => t.ClubId == clubId && t.GroupId == groupId && t.UserId == r.UserId))
            .OrderBy(r => r.User.DisplayName)
            .Select(r => new TrainerInfo(r.UserId, r.User.DisplayName, r.User.Email))
            .ToListAsync();
        return Results.Ok(trainers);
    }

    /// <summary>Safe to repeat: assigning someone who already trains the group changes nothing.</summary>
    private static async Task<IResult> AddTrainer(
        long groupId, long userId, UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time)
    {
        if (!GroupMembershipRules.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        if (!await db.TrainingGroups.AnyAsync(g => g.Id == groupId && g.ClubId == clubId)) return Results.NotFound();

        if (!await db.ClubUserRoles.AnyAsync(r => r.ClubId == clubId && r.UserId == userId && r.Role == ClubRoles.Trainer))
            return Invalid("userId", "Korisnik nije trener ovog kluba.");

        if (await db.GroupTrainers.AnyAsync(t => t.ClubId == clubId && t.GroupId == groupId && t.UserId == userId))
            return Results.NoContent();

        db.GroupTrainers.Add(new GroupTrainer { ClubId = clubId, GroupId = groupId, UserId = userId });
        db.Audit(http, user, time, "group.trainer_add", "group", groupId);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { /* assigned by a parallel request: the result is the same */ }

        return Results.NoContent();
    }

    private static async Task<IResult> RemoveTrainer(
        long groupId, long userId, UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time)
    {
        if (!GroupMembershipRules.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        await using var tx = await db.Database.BeginTransactionAsync();
        var removed = await db.GroupTrainers
            .Where(t => t.ClubId == clubId && t.GroupId == groupId && t.UserId == userId)
            .ExecuteDeleteAsync();
        if (removed == 0) return Results.NotFound();

        db.Audit(http, user, time, "group.trainer_remove", "group", groupId);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Results.NoContent();
    }

    // ----- groups of one member -----------------------------------------------------------------

    /// <summary>
    /// The groups a member is or was in. Who may look at the member is decided by the member list;
    /// a trainer additionally sees only the groups they run themselves.
    /// </summary>
    private static async Task<IResult> MemberGroups(long memberId, UfcxDbContext db, ClaimsPrincipal user)
    {
        if (!await MemberEndpoints.Visible(db, user).AnyAsync(m => m.Id == memberId)) return Results.NotFound();

        var clubId = user.GetClubId();
        var userId = user.GetUserId();

        var query = db.GroupMemberships.AsNoTracking().Where(gm => gm.ClubId == clubId && gm.MemberId == memberId);
        if (MemberAccess.ScopeFor(user.GetRoles()) == MemberScope.TrainedGroups)
            query = query.Where(gm => db.GroupTrainers.Any(t => t.ClubId == clubId && t.UserId == userId && t.GroupId == gm.GroupId));

        var rows = await query
            .OrderBy(gm => gm.LeftOn != null).ThenBy(gm => gm.Group.Name).ThenByDescending(gm => gm.JoinedOn)
            .Select(gm => new MemberGroupInfo(gm.GroupId, gm.Group.Name, gm.Group.Sport.Name, gm.JoinedOn, gm.LeftOn))
            .ToListAsync();
        return Results.Ok(rows);
    }
}
