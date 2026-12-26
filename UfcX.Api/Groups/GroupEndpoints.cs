using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Api.Members;
using UfcX.Core.Auth;

namespace UfcX.Api.Groups;

public static class GroupEndpoints
{
    public static void MapGroupEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/groups", ListGroups);
        api.MapPost("/groups", CreateGroup);
        api.MapPut("/groups/{groupId:long}", UpdateGroup);
        api.MapGet("/groups/{groupId:long}/sessions", ListSessions);
        api.MapPost("/groups/{groupId:long}/sessions", CreateSession);
        api.MapPut("/sessions/{sessionId:long}", UpdateSession);
        api.MapDelete("/sessions/{sessionId:long}", DeleteSession);
        api.MapGet("/sessions/{sessionId:long}/attendance", GetAttendance);
        api.MapPut("/sessions/{sessionId:long}/attendance", RecordAttendance);
        api.MapGet("/members/{memberId:long}/attendance", MemberAttendance);
    }

    // ----- what a person may see or change -------------------------------------------------

    /// <summary>Groups whose schedule the account may see.</summary>
    private static IQueryable<TrainingGroup> VisibleGroups(UfcxDbContext db, ClaimsPrincipal user)
    {
        var clubId = user.GetClubId();
        var userId = user.GetUserId();
        var all = db.TrainingGroups.Where(g => g.ClubId == clubId);
        var links = MemberLinks.Active(db, clubId);

        return MemberAccess.ScopeFor(user.GetRoles()) switch
        {
            MemberScope.AllInClub => all,
            MemberScope.TrainedGroups => all.Where(g =>
                db.GroupTrainers.Any(t => t.ClubId == clubId && t.UserId == userId && t.GroupId == g.Id)),
            MemberScope.LinkedOnly => all.Where(g => db.GroupMemberships.Any(gm =>
                gm.ClubId == clubId && gm.GroupId == g.Id && gm.LeftOn == null &&
                links.Any(l => l.UserId == userId && l.MemberId == gm.MemberId))),
            _ => all.Where(_ => false)
        };
    }

    /// <summary>Groups the account may run: an admin any group of the club, a trainer only their own.</summary>
    private static IQueryable<TrainingGroup> RunnableGroups(UfcxDbContext db, ClaimsPrincipal user)
    {
        var clubId = user.GetClubId();
        var userId = user.GetUserId();
        var roles = user.GetRoles();
        var all = db.TrainingGroups.Where(g => g.ClubId == clubId);

        if (roles.Contains(ClubRoles.Admin)) return all;
        if (roles.Contains(ClubRoles.Trainer))
            return all.Where(g => db.GroupTrainers.Any(t => t.ClubId == clubId && t.UserId == userId && t.GroupId == g.Id));
        return all.Where(_ => false);
    }

    private static async Task<DateOnly> LocalDateAsync(UfcxDbContext db, long clubId, DateTimeOffset at)
    {
        var timezone = await db.ClubSettings.Where(s => s.ClubId == clubId)
            .Select(s => s.Timezone).FirstOrDefaultAsync();
        try
        {
            var zone = timezone is null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(timezone);
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
        }
        catch (TimeZoneNotFoundException)
        {
            return DateOnly.FromDateTime(at.UtcDateTime);
        }
    }

    private static IResult Problem(string title, int status) => Results.Problem(title: title, statusCode: status);

    private static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    // ----- groups --------------------------------------------------------------------------

    private static async Task<IResult> ListGroups(UfcxDbContext db, ClaimsPrincipal user)
    {
        var groups = await VisibleGroups(db, user).OrderBy(g => g.Name)
            .Select(g => new GroupSummary(g.Id, g.Name, g.SportId, g.Sport.Name, g.IsActive))
            .ToListAsync();
        return Results.Ok(groups);
    }

    private static async Task<IResult> CreateGroup(CreateGroupRequest request, UfcxDbContext db, ClaimsPrincipal user)
    {
        if (!AttendanceRules.CanCreateGroups(user.GetRoles())) return Results.Forbid();

        var name = request.Name?.Trim() ?? "";
        if (name.Length is 0 or > 100) return Invalid("name", "Naziv je obavezan (najviše 100 znakova).");

        var clubId = user.GetClubId();
        var sport = await db.Sports.AsNoTracking().FirstOrDefaultAsync(s => s.Id == request.SportId && s.ClubId == clubId);
        if (sport is null) return Invalid("sportId", "Sport ne postoji.");
        if (!sport.IsActive) return Invalid("sportId", "Sport nije aktivan.");

        var group = new TrainingGroup { ClubId = clubId, SportId = sport.Id, Name = name };
        db.TrainingGroups.Add(group);

        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Problem("Grupa s tim nazivom već postoji.", StatusCodes.Status409Conflict); }

        return Results.Created($"/api/groups/{group.Id}",
            new GroupSummary(group.Id, group.Name, sport.Id, sport.Name, group.IsActive));
    }

    private static void Audit(UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time,
        string action, string entityType, long entityId) =>
        db.AuditLog.Add(new AuditLogEntry
        {
            ClubId = user.GetClubId(), UserId = user.GetUserId(), Action = action, EntityType = entityType,
            EntityId = entityId, OccurredAt = time.GetUtcNow(), IpAddress = http.Connection.RemoteIpAddress
        });

    /// <summary>
    /// Renames a group or switches it off and on (admin). The sport of a group does not change, because the
    /// history (members, trainings) belongs to it. A group can only be switched on again while its sport is active.
    /// </summary>
    private static async Task<IResult> UpdateGroup(
        long groupId, UpdateGroupRequest request, UfcxDbContext db, ClaimsPrincipal user, HttpContext http, TimeProvider time)
    {
        if (!AttendanceRules.CanCreateGroups(user.GetRoles())) return Results.Forbid();

        var name = request.Name?.Trim() ?? "";
        if (name.Length is 0 or > 100) return Invalid("name", "Naziv je obavezan (najviše 100 znakova).");
        if (request.IsActive is not { } isActive) return Invalid("isActive", "Upiši je li grupa aktivna.");

        var clubId = user.GetClubId();
        var group = await db.TrainingGroups.Include(g => g.Sport)
            .FirstOrDefaultAsync(g => g.Id == groupId && g.ClubId == clubId);
        if (group is null) return Results.NotFound();

        if (isActive && !group.IsActive && !group.Sport.IsActive)
            return Problem("Sport ove grupe nije aktivan. Prvo ga aktiviraj.", StatusCodes.Status409Conflict);

        group.Name = name;
        group.IsActive = isActive;
        Audit(db, http, user, time, "group.update", "group", group.Id);

        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Problem("Grupa s tim nazivom već postoji.", StatusCodes.Status409Conflict); }

        return Results.Ok(new GroupSummary(group.Id, group.Name, group.SportId, group.Sport.Name, group.IsActive));
    }

    // ----- sessions ------------------------------------------------------------------------

    private static async Task<IResult> ListSessions(
        long groupId, UfcxDbContext db, ClaimsPrincipal user, TimeProvider time,
        DateTimeOffset? from = null, DateTimeOffset? to = null)
    {
        if (!await VisibleGroups(db, user).AnyAsync(g => g.Id == groupId)) return Results.NotFound();

        var now = time.GetUtcNow();
        // Npgsql accepts only UTC instants, and a phone sends its local offset.
        var start = (from ?? now.AddDays(-30)).ToUniversalTime();
        var end = (to ?? now.AddDays(30)).ToUniversalTime();
        if (end < start || end - start > TimeSpan.FromDays(366))
            return Invalid("to", "Razdoblje mora biti uzlazno i najviše godinu dana.");

        var sessions = await db.TrainingSessions
            .Where(s => s.GroupId == groupId && s.ClubId == user.GetClubId() && s.StartsAt >= start && s.StartsAt <= end)
            .OrderBy(s => s.StartsAt)
            .Select(s => new SessionSummary(s.Id, s.GroupId, s.StartsAt, s.EndsAt, s.TrainerUserId))
            .ToListAsync();
        return Results.Ok(sessions);
    }

    private static async Task<IResult> CreateSession(
        long groupId, CreateSessionRequest request, UfcxDbContext db, ClaimsPrincipal user)
    {
        var roles = user.GetRoles();
        if (!AttendanceRules.CanRecord(roles)) return Results.Forbid();

        var group = await RunnableGroups(db, user).AsNoTracking().FirstOrDefaultAsync(g => g.Id == groupId);
        if (group is null) return Results.NotFound();
        if (!group.IsActive) return Problem("Grupa nije aktivna.", StatusCodes.Status409Conflict);

        // Npgsql accepts only UTC instants, and a phone sends its local offset (+01:00 or +02:00 in Croatia).
        var startsAt = request.StartsAt.ToUniversalTime();
        var endsAt = request.EndsAt.ToUniversalTime();

        var error = SessionRules.Validate(startsAt, endsAt);
        if (error is not null) return Invalid("endsAt", error);

        var session = new TrainingSession
        {
            ClubId = group.ClubId,
            GroupId = group.Id,
            StartsAt = startsAt,
            EndsAt = endsAt,
            TrainerUserId = roles.Contains(ClubRoles.Trainer) ? user.GetUserId() : null
        };
        db.TrainingSessions.Add(session);
        await db.SaveChangesAsync();

        return Results.Created($"/api/sessions/{session.Id}/attendance",
            new SessionSummary(session.Id, session.GroupId, session.StartsAt, session.EndsAt, session.TrainerUserId));
    }

    /// <summary>
    /// Changes the time of a training (an admin any, a trainer of their own groups). Once attendance is recorded the
    /// training may only move within the same day, because the recorded members were in the group on that day.
    /// </summary>
    private static async Task<IResult> UpdateSession(
        long sessionId, UpdateSessionRequest request, UfcxDbContext db, ClaimsPrincipal user, HttpContext http, TimeProvider time)
    {
        if (!AttendanceRules.CanRecord(user.GetRoles())) return Results.Forbid();
        if (request.StartsAt is not { } requestedStart || request.EndsAt is not { } requestedEnd)
            return Invalid("startsAt", "Upiši početak i kraj treninga.");

        if (await RunnableSessionAsync(db, user, sessionId) is null) return Results.NotFound();

        var session = await db.TrainingSessions.FirstAsync(s => s.Id == sessionId);
        var group = await db.TrainingGroups.AsNoTracking().FirstAsync(g => g.Id == session.GroupId);
        if (!group.IsActive) return Problem("Grupa nije aktivna.", StatusCodes.Status409Conflict);

        var startsAt = requestedStart.ToUniversalTime();
        var endsAt = requestedEnd.ToUniversalTime();
        var error = SessionRules.Validate(startsAt, endsAt);
        if (error is not null) return Invalid("endsAt", error);

        if (await db.Attendance.AnyAsync(a => a.SessionId == sessionId))
        {
            var before = await LocalDateAsync(db, session.ClubId, session.StartsAt);
            var after = await LocalDateAsync(db, session.ClubId, startsAt);
            if (before != after)
                return Problem("Dolasci su već evidentirani pa se trening ne može prebaciti na drugi dan.", StatusCodes.Status409Conflict);
        }

        session.StartsAt = startsAt;
        session.EndsAt = endsAt;
        Audit(db, http, user, time, "session.update", "session", session.Id);
        await db.SaveChangesAsync();

        return Results.Ok(new SessionSummary(session.Id, session.GroupId, session.StartsAt, session.EndsAt, session.TrainerUserId));
    }

    /// <summary>Cancels a training that nobody was marked at. With recorded attendance it stays, so the history is not lost.</summary>
    private static async Task<IResult> DeleteSession(
        long sessionId, UfcxDbContext db, ClaimsPrincipal user, HttpContext http, TimeProvider time)
    {
        if (!AttendanceRules.CanRecord(user.GetRoles())) return Results.Forbid();
        if (await RunnableSessionAsync(db, user, sessionId) is null) return Results.NotFound();

        if (await db.Attendance.AnyAsync(a => a.SessionId == sessionId))
            return Problem("Za ovaj trening su već evidentirani dolasci pa se ne može otkazati.", StatusCodes.Status409Conflict);

        var session = await db.TrainingSessions.FirstAsync(s => s.Id == sessionId);
        db.TrainingSessions.Remove(session);
        Audit(db, http, user, time, "session.cancel", "session", session.Id);
        await db.SaveChangesAsync();

        return Results.NoContent();
    }

    // ----- attendance ----------------------------------------------------------------------

    /// <summary>The session, if it belongs to a group the account may run (two simple queries, no tricks).</summary>
    private static async Task<TrainingSession?> RunnableSessionAsync(UfcxDbContext db, ClaimsPrincipal user, long sessionId)
    {
        var clubId = user.GetClubId();
        var session = await db.TrainingSessions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.ClubId == clubId);
        if (session is null) return null;

        var runnable = await RunnableGroups(db, user).AnyAsync(g => g.Id == session.GroupId);
        return runnable ? session : null;
    }

    private static async Task<IResult> GetAttendance(long sessionId, UfcxDbContext db, ClaimsPrincipal user)
    {
        if (!AttendanceRules.CanRecord(user.GetRoles())) return Results.Forbid();

        var session = await RunnableSessionAsync(db, user, sessionId);
        if (session is null) return Results.NotFound();

        var day = await LocalDateAsync(db, session.ClubId, session.StartsAt);
        var rows = await db.GroupMemberships
            .Where(gm => gm.GroupId == session.GroupId && gm.ClubId == session.ClubId &&
                         gm.JoinedOn <= day && (gm.LeftOn == null || gm.LeftOn >= day))
            .Select(gm => new
            {
                gm.MemberId,
                gm.Member.FullName,
                Status = db.Attendance.Where(a => a.SessionId == sessionId && a.MemberId == gm.MemberId)
                    .Select(a => a.Status).FirstOrDefault()
            })
            .OrderBy(r => r.FullName)
            .ToListAsync();

        return Results.Ok(rows.Select(r => new AttendanceRow(r.MemberId, r.FullName, r.Status)).ToList());
    }

    private static async Task<IResult> RecordAttendance(
        long sessionId, RecordAttendanceRequest request, UfcxDbContext db, ClaimsPrincipal user, TimeProvider time)
    {
        if (!AttendanceRules.CanRecord(user.GetRoles())) return Results.Forbid();

        var session = await RunnableSessionAsync(db, user, sessionId);
        if (session is null) return Results.NotFound();

        var entries = request.Entries ?? [];
        if (entries.Count == 0 || entries.Count > 500) return Invalid("entries", "Pošalji od 1 do 500 unosa.");
        if (entries.Any(e => !AttendanceStatuses.IsValid(e.Status))) return Invalid("entries", "Nepoznat status.");
        if (entries.Select(e => e.MemberId).Distinct().Count() != entries.Count)
            return Invalid("entries", "Isti član je naveden više puta.");

        // Everyone must have been in the group on the day of the session.
        var day = await LocalDateAsync(db, session.ClubId, session.StartsAt);
        var ids = entries.Select(e => e.MemberId).ToList();
        var inGroup = (await db.GroupMemberships
            .Where(gm => gm.GroupId == session.GroupId && gm.ClubId == session.ClubId && ids.Contains(gm.MemberId))
            .Select(gm => new { gm.MemberId, gm.JoinedOn, gm.LeftOn })
            .ToListAsync())
            .Where(gm => AttendanceRules.WasInGroupOn(gm.JoinedOn, gm.LeftOn, day))
            .Select(gm => gm.MemberId).ToHashSet();
        if (ids.Any(id => !inGroup.Contains(id)))
            return Invalid("entries", "Svi članovi moraju biti u grupi na dan treninga.");

        var existing = await db.Attendance.Where(a => a.SessionId == sessionId && ids.Contains(a.MemberId)).ToListAsync();
        var now = time.GetUtcNow();
        var userId = user.GetUserId();

        foreach (var entry in entries)
        {
            var row = existing.FirstOrDefault(a => a.MemberId == entry.MemberId);
            if (row is null)
                db.Attendance.Add(new Attendance
                {
                    ClubId = session.ClubId, SessionId = sessionId, MemberId = entry.MemberId,
                    Status = entry.Status, RecordedByUserId = userId, RecordedAt = now
                });
            else
            {
                row.Status = entry.Status;
                row.RecordedByUserId = userId;
                row.RecordedAt = now;
            }
        }

        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Problem("Dolasci su istovremeno promijenjeni; pokušaj ponovno.", StatusCodes.Status409Conflict); }

        return await GetAttendance(sessionId, db, user);
    }

    /// <summary>One member's attendance. Who may look is decided by the same rule as the member list.</summary>
    private static async Task<IResult> MemberAttendance(long memberId, UfcxDbContext db, ClaimsPrincipal user)
    {
        if (!await MemberEndpoints.Visible(db, user).AnyAsync(m => m.Id == memberId)) return Results.NotFound();

        var items = await db.Attendance
            .Where(a => a.MemberId == memberId && a.ClubId == user.GetClubId())
            .OrderByDescending(a => a.Session.StartsAt)
            .Take(200)
            .Select(a => new MemberAttendanceItem(a.SessionId, a.Session.GroupId, a.Session.StartsAt, a.Status))
            .ToListAsync();
        return Results.Ok(items);
    }
}
