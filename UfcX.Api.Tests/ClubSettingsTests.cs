using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Clubs;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>Every test works in its own new club, because the settings belong to the club.</summary>
[Collection(ApiCollection.Name)]
public class ClubSettingsTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";
    private const string Url = "/api/club/settings";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";

    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private async Task<(long ClubId, HttpClient Admin)> NewClubAsync(bool withSettingsRow)
    {
        var clubId = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            if (withSettingsRow) club.Settings = new ClubSettings();
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            return club.Id;
        });
        var email = NewEmail();
        await fixture.AddUserInClubAsync(email, Password, ClubRoles.Admin, clubId);
        return (clubId, await SignInAsync(email));
    }

    private async Task<HttpClient> NewUserAsync(long clubId, string role)
    {
        var email = NewEmail();
        await fixture.AddUserInClubAsync(email, Password, role, clubId);
        return await SignInAsync(email);
    }

    private static ClubSettingsRequest Request(string? timezone = "Europe/Zagreb", int months = 12,
        int[]? membership = null, int[]? medical = null) =>
        new(timezone, months, membership ?? [7, 1], medical ?? [30, 7]);

    private static async Task<ClubSettingsInfo> ReadAsync(HttpClient admin) =>
        (await admin.GetFromJsonAsync<ClubSettingsInfo>(Url))!;

    private Task<ClubSettings> RowAsync(long clubId) =>
        fixture.WithDbAsync(async db => await db.ClubSettings.AsNoTracking().SingleAsync(s => s.ClubId == clubId));

    [Fact]
    public async Task A_club_without_a_settings_row_shows_the_defaults()
    {
        var (_, admin) = await NewClubAsync(withSettingsRow: false);

        var settings = await ReadAsync(admin);

        Assert.Equal("Europe/Zagreb", settings.Timezone);
        Assert.Equal("EUR", settings.Currency);
        Assert.Equal(12, settings.MedicalValidityMonths);
        Assert.Equal(new[] { 7, 1 }, settings.MembershipReminderDays);
        Assert.Equal(new[] { 30, 7 }, settings.MedicalReminderDays);
    }

    [Fact]
    public async Task Saving_creates_the_row_when_the_club_has_none()
    {
        var (clubId, admin) = await NewClubAsync(withSettingsRow: false);

        var response = await admin.PutAsJsonAsync(Url, Request("Europe/London", 6, [3, 14, 3], [60]));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var row = await RowAsync(clubId);
        Assert.Equal("Europe/London", row.Timezone);
        Assert.Equal((short)6, row.MedicalValidityMonths);
        Assert.Equal(new short[] { 14, 3 }, row.MembershipReminderDays);
        Assert.Equal(new short[] { 60 }, row.MedicalReminderDays);
    }

    [Fact]
    public async Task Saving_changes_an_existing_row_and_reading_gives_the_new_values()
    {
        var (clubId, admin) = await NewClubAsync(withSettingsRow: true);

        var saved = await admin.PutAsJsonAsync(Url, Request("Europe/Berlin", 24, [10, 5, 2], [45, 14, 7]));
        var body = await saved.Content.ReadFromJsonAsync<ClubSettingsInfo>();
        var read = await ReadAsync(admin);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("Europe/Berlin", body!.Timezone);
        Assert.Equal("Europe/Berlin", read.Timezone);
        Assert.Equal(24, read.MedicalValidityMonths);
        Assert.Equal(new[] { 10, 5, 2 }, read.MembershipReminderDays);
        Assert.Equal(new[] { 45, 14, 7 }, read.MedicalReminderDays);
        var rows = await fixture.WithDbAsync(async db => await db.ClubSettings.CountAsync(s => s.ClubId == clubId));
        Assert.Equal(1, rows);
    }

    [Fact]
    public async Task The_currency_cannot_be_changed_here()
    {
        var (clubId, admin) = await NewClubAsync(withSettingsRow: true);

        var response = await admin.PutAsJsonAsync(Url, new
        {
            timezone = "Europe/Zagreb", currency = "USD", medicalValidityMonths = 12,
            membershipReminderDays = new[] { 7 }, medicalReminderDays = new[] { 30 }
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("EUR", (await RowAsync(clubId)).Currency);
    }

    [Fact]
    public async Task Values_that_make_no_sense_are_refused_and_nothing_is_saved()
    {
        var (clubId, admin) = await NewClubAsync(withSettingsRow: true);

        var cases = new (ClubSettingsRequest Request, string Field)[]
        {
            (Request(timezone: "Mars/Olympus"), "timezone"),
            (Request(timezone: ""), "timezone"),
            (Request(timezone: null), "timezone"),
            (Request(months: 0), "medicalValidityMonths"),
            (Request(months: 61), "medicalValidityMonths"),
            (Request(membership: []), "membershipReminderDays"),
            (Request(membership: [-1]), "membershipReminderDays"),
            (Request(membership: [366]), "membershipReminderDays"),
            (new ClubSettingsRequest("Europe/Zagreb", 12, null, [30]), "membershipReminderDays"),
            (Request(medical: []), "medicalReminderDays"),
            (Request(medical: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11]), "medicalReminderDays"),
        };
        foreach (var (request, field) in cases)
        {
            var response = await admin.PutAsJsonAsync(Url, request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(field, await response.Content.ReadAsStringAsync());
        }

        var row = await RowAsync(clubId);
        Assert.Equal("Europe/Zagreb", row.Timezone);
        Assert.Equal((short)12, row.MedicalValidityMonths);
        Assert.Equal(new short[] { 7, 1 }, row.MembershipReminderDays);
        Assert.Equal(new short[] { 30, 7 }, row.MedicalReminderDays);
    }

    [Fact]
    public async Task A_trainer_and_a_member_can_neither_read_nor_change_the_settings()
    {
        var (clubId, _) = await NewClubAsync(withSettingsRow: true);

        foreach (var role in new[] { ClubRoles.Trainer, ClubRoles.Member })
        {
            var client = await NewUserAsync(clubId, role);

            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(Url, Request(months: 3))).StatusCode);
        }

        Assert.Equal((short)12, (await RowAsync(clubId)).MedicalValidityMonths);
    }

    [Fact]
    public async Task Someone_who_is_not_signed_in_gets_nothing()
    {
        var anonymous = fixture.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(Url, Request())).StatusCode);
    }

    [Fact]
    public async Task An_admin_changes_only_their_own_club()
    {
        var (firstId, first) = await NewClubAsync(withSettingsRow: true);
        var (secondId, second) = await NewClubAsync(withSettingsRow: true);

        await first.PutAsJsonAsync(Url, Request(months: 3));

        Assert.Equal((short)3, (await RowAsync(firstId)).MedicalValidityMonths);
        Assert.Equal((short)12, (await RowAsync(secondId)).MedicalValidityMonths);
        Assert.Equal(12, (await ReadAsync(second)).MedicalValidityMonths);
    }
}
