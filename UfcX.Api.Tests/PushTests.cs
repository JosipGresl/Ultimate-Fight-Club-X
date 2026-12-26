using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Api.Notifications;
using UfcX.Api.Push;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

[Collection(ApiCollection.Name)]
public class PushTests(ApiFixture api)
{
    private sealed class FakeSender : IPushSender
    {
        public bool Supports(string platform) => true;

        public Task<PushResult> SendAsync(string platform, string token, string title, string body, CancellationToken ct) =>
            Task.FromResult(token == "old-phone" ? PushResult.DeviceGone : PushResult.Sent);
    }

    [Fact]
    public async Task A_registered_phone_gets_the_notice_and_a_removed_app_is_forgotten()
    {
        await api.WithDbAsync(db => db.NotificationDeliveries
            .Where(d => d.Status == DeliveryStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DeliveryStatus.Skipped)));
        var userId = await api.AddUserAsync("push@test.example", "correct-horse-battery", ClubRoles.Trainer);
        var client = api.CreateClient();
        var login = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("push@test.example", "correct-horse-battery", null)))
            .Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.AccessToken);

        foreach (var token in new[] { "new-phone", "old-phone" })
        {
            var response = await client.PutAsJsonAsync("/api/me/push-devices", new PushDeviceRequest(token, "android"));
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
        var bad = await client.PutAsJsonAsync("/api/me/push-devices", new PushDeviceRequest("../x", "ios"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        await api.WithDbAsync(db => NotificationWriter.TryWriteAsync(db, api.ClubId, userId, null,
            NotificationTypes.MedicalExpiring, "Liječnički pregled uskoro ističe", "Potrebno je obaviti novi.",
            null, "push-test", CancellationToken.None));

        var sent = await api.WithDbAsync(db =>
            new PushDispatcher(db, new FakeSender(), TimeProvider.System, NullLogger<PushDispatcher>.Instance)
                .RunAsync(CancellationToken.None));

        Assert.Equal(1, sent);
        var active = await api.WithDbAsync(db => db.PushDevices.Where(d => d.UserId == userId && d.IsActive)
            .Select(d => d.Token).ToListAsync());
        Assert.Equal(["new-phone"], active);
    }
}
