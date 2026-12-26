namespace UfcX.Client;

public record AuditEntry(long Id, DateTimeOffset OccurredAt, long? UserId, string? UserName,
    string Action, string EntityType, long? EntityId);

public record ReminderRunResult(int Created, int AlreadyExisting);

/// <summary>Taking documents and consents back, the audit log and the reminders (all admin only on the server).</summary>
public static class StaffRecordsApi
{
    /// <summary>One page of the audit log, newest first. Give the smallest Id of the previous page as beforeId to get the next.</summary>
    public static Task<List<AuditEntry>> GetAuditLogAsync(this ApiClient api, int limit = AuditTexts.PageSize,
        long? beforeId = null, string? action = null, CancellationToken ct = default)
    {
        var query = new List<string> { $"limit={limit}" };
        if (beforeId is { } before) query.Add($"beforeId={before}");
        if (!string.IsNullOrWhiteSpace(action)) query.Add("action=" + Uri.EscapeDataString(action.Trim()));
        return api.GetAsync<List<AuditEntry>>("api/audit-log?" + string.Join("&", query), ct);
    }

    /// <summary>Deletes a scan. What rested on it goes with it (see <see cref="RecordTexts.DeleteConfirm"/>).</summary>
    public static Task DeleteDocumentAsync(this ApiClient api, long documentId, CancellationToken ct = default) =>
        api.DeleteAsync($"api/documents/{documentId}", ct);

    /// <summary>The member withdraws consent: all of their consents end today.</summary>
    public static Task RevokeConsentsAsync(this ApiClient api, long memberId, CancellationToken ct = default) =>
        api.PostAsync($"api/members/{memberId}/consents/revoke", null, ct);

    /// <summary>Starts the reminders now; the server also does it every hour.</summary>
    public static Task<ReminderRunResult> RunRemindersAsync(this ApiClient api, CancellationToken ct = default) =>
        api.PostAsync<ReminderRunResult>("api/reminders/run", null, ct);
}

/// <summary>Texts for the audit log screen (no UI, so they can be tested).</summary>
public static class AuditTexts
{
    public const int PageSize = 50;

    public static string ActionLabel(string action) => action switch
    {
        "document.upload" => "Učitan dokument",
        "document.view" => "Otvoren dokument",
        "document.delete" => "Obrisan dokument",
        "consent.revoke" => "Povučena suglasnost",
        "member.create" => "Dodan član",
        "member.update" => "Izmjena podataka člana",
        "member.anonymize" => "Podaci člana obrisani",
        "member.leave" => "Član napustio klub",
        "member.group_join" => "Član dodan u grupu",
        "member.group_leave" => "Član izašao iz grupe",
        "payment.cash" => "Evidentirana gotovina",
        "fee_plan.create" => "Dodan cjenik",
        "fee_plan.update" => "Izmjena cjenika",
        "settings.update" => "Izmjena postavki kluba",
        "group.trainer_add" => "Trener dodan grupi",
        "group.trainer_remove" => "Trener maknut iz grupe",
        "user.login_failed" => "Neuspjela prijava",
        "invitation.accept" => "Pozivnica prihvaćena",
        "member.access_remove" => "Uklonjen pristup članu",
        "member.rejoin" => "Član vraćen u klub",
        "user.password_change" => "Promjena lozinke",
        "user.password_reset" => "Nova lozinka za račun",
        "user.deactivate" => "Račun deaktiviran",
        "user.activate" => "Račun aktiviran",
        "invitation.create" => "Pozivnica poslana",
        "invitation.request" => "Zatražena pozivnica",
        "invitation.approve" => "Pozivnica odobrena",
        "invitation.revoke" => "Pozivnica povučena",
        "sport.update" => "Izmjena sporta",
        "group.update" => "Izmjena grupe",
        "session.update" => "Izmjena treninga",
        "session.cancel" => "Otkazan trening",
        _ => action
    };

    private static string EntityLabel(string type) => type switch
    {
        "document" => "dokument",
        "member" => "član",
        "user" => "račun",
        "invitation" => "pozivnica",
        "sport" => "sport",
        "group" => "grupa",
        "session" => "trening",
        "fee_plan" => "cjenik",
        "membership_period" => "članarina",
        "club" => "klub",
        _ => type
    };

    /// <summary>"dokument #12", or just "dokument" when no id was written.</summary>
    public static string EntityText(string type, long? id) => id is { } value ? $"{EntityLabel(type)} #{value}" : EntityLabel(type);

    /// <summary>"21.12.2026. 18:30" in the given time zone.</summary>
    public static string When(DateTimeOffset at, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(at, zone);
        return $"{local:dd.MM.yyyy.} {local:HH:mm}";
    }

    /// <summary>"21.12.2026. 18:30 · Ana Admin · dokument #12". An entry without a person was made by the system.</summary>
    public static string Line(AuditEntry entry, TimeZoneInfo zone) =>
        $"{When(entry.OccurredAt, zone)} · {(string.IsNullOrWhiteSpace(entry.UserName) ? "sustav" : entry.UserName)} · {EntityText(entry.EntityType, entry.EntityId)}";

    /// <summary>The Id to ask the next page with, or null when the page was not full (there is no more).</summary>
    public static long? NextCursor(IReadOnlyCollection<AuditEntry> page, int limit = PageSize) =>
        page.Count >= limit && page.Count > 0 ? page.Min(e => e.Id) : null;
}

/// <summary>Texts and small rules for taking documents and consents back, and for the reminder button.</summary>
public static class RecordTexts
{
    /// <summary>Only an admin deletes scans and withdraws consents.</summary>
    public static bool CanTakeBack(bool isAdmin) => isAdmin;

    /// <summary>The consent can only be withdrawn while there is one.</summary>
    public static bool CanRevokeConsent(bool isAdmin, bool consentPresent) => isAdmin && consentPresent;

    public static string DeleteConfirm(string documentKind) => documentKind switch
    {
        DocumentTexts.MedicalExamKind =>
            "Obrisati ovaj sken? Briše se i liječnički pregled koji se na njega odnosi, pa članu ostaje bez pregleda dok ne učitaš ispravan.",
        DocumentTexts.MemberConsentKind or DocumentTexts.GuardianConsentKind =>
            "Obrisati ovaj sken? Suglasnost koja se na njega odnosi se završava, pa članu opet nedostaje suglasnost.",
        _ => "Obrisati ovaj sken?"
    };

    public static string RevokeConfirm(string fullName) =>
        $"{fullName} povlači suglasnost? Suglasnost završava danas, a skenovi ostaju kao zapis o potpisu. Novu suglasnost možeš unijeti poslije.";

    /// <summary>What the reminder button reports. The numbers count notices, one for each person who is told.</summary>
    public static string ReminderResult(ReminderRunResult result) =>
        result.Created == 0 && result.AlreadyExisting == 0
            ? "Nema ničega za dojaviti: nijedna članarina ni pregled trenutno ne ističe."
            : $"Nove obavijesti: {result.Created}. Već poslano ranije: {result.AlreadyExisting}.";
}
