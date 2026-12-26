using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using UfcX.Api.Domain;
using UfcX.Api.Email;
using UfcX.Api.Notifications;

namespace UfcX.Api.Tests;

[Collection(ApiCollection.Name)]
public class EmailTests(ApiFixture api)
{
    private sealed class FakeSender : IEmailSender
    {
        public bool Fail;
        public List<string> To { get; } = [];
        public bool IsEnabled => true;
        public bool ReachesRecipient => true;

        public Task SendAsync(string to, string subject, string text, CancellationToken ct)
        {
            if (Fail) throw new InvalidOperationException("mail server is down");
            To.Add(to);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task A_waiting_email_is_retried_and_then_sent_only_once()
    {
        // The database is shared with the other tests: set their waiting e-mails aside.
        await api.WithDbAsync(db => db.NotificationDeliveries
            .Where(d => d.Status == DeliveryStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DeliveryStatus.Skipped)));
        var userId = await api.AddUserAsync("mail@test.example", "correct-horse-battery", null);
        await api.WithDbAsync(db => NotificationWriter.TryWriteAsync(db, api.ClubId, userId, null,
            NotificationTypes.MedicalExpiring, "Liječnički pregled uskoro ističe", "Potrebno je obaviti novi.",
            null, "email-test", CancellationToken.None));
        var sender = new FakeSender { Fail = true };

        Task<int> Run() => api.WithDbAsync(db =>
            new EmailDispatcher(db, sender, TimeProvider.System, NullLogger<EmailDispatcher>.Instance)
                .RunAsync(CancellationToken.None));

        Assert.Equal(0, await Run());
        sender.Fail = false;
        Assert.Equal(1, await Run());
        Assert.Equal(0, await Run());
        Assert.Equal(["mail@test.example"], sender.To);
    }
}
