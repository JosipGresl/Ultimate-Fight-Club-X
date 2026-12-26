namespace UfcX.Client;

/// <summary>An account linked to a member. HasAccess is false when the link no longer opens anything.</summary>
public record MemberAccountInfo(long UserId, string Email, string DisplayName, string AccessAs, bool HasAccess);

/// <summary>Who has access to a member's data (admin only).</summary>
public static class MemberAccountsApi
{
    public static Task<List<MemberAccountInfo>> GetMemberAccountsAsync(this ApiClient api, long memberId, CancellationToken ct = default) =>
        api.GetAsync<List<MemberAccountInfo>>($"api/members/{memberId}/accounts", ct);

    public static Task RemoveMemberAccountAsync(this ApiClient api, long memberId, long userId, CancellationToken ct = default) =>
        api.DeleteAsync($"api/members/{memberId}/accounts/{userId}", ct);
}

public static class MemberAccountTexts
{
    /// <summary>"Skrbnik (roditelj) · ana@mail.hr", and a note when the access has already ended.</summary>
    public static string Details(MemberAccountInfo account) =>
        $"{AccountTexts.RoleLabel(account.AccessAs)} · {account.Email}" + (account.HasAccess ? "" : " · pristup je istekao");

    public static string RemoveConfirm(MemberAccountInfo account, string memberName) =>
        $"Ukloniti pristup za {account.DisplayName}? Račun više neće vidjeti podatke ni dokumente člana {memberName}. " +
        "Za ponovni pristup treba nova pozivnica.";
}
