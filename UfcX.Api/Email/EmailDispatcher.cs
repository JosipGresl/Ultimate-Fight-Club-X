using Microsoft.EntityFrameworkCore;
using UfcX.Api.Data;
using UfcX.Api.Domain;

namespace UfcX.Api.Email;

/// <summary>
/// Sends the e-mails that are waiting. NotificationWriter already leaves a "pending" delivery next to every notice,
/// so a mail server that is down only delays a message: it stays pending and is tried again.
/// </summary>
public class EmailDispatcher(UfcxDbContext db, IEmailSender sender, TimeProvider time, ILogger<EmailDispatcher> log)
{
    public const int MaxAttempts = 100;   // one try every 5 minutes: a little over 8 hours
    /// <summary>Older notices are not sent. This also keeps old ones quiet on the day e-mail is switched on.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(3);

    public async Task<int> RunAsync(CancellationToken ct)
    {
        var cutoff = time.GetUtcNow() - MaxAge;
        await db.NotificationDeliveries
            .Where(d => d.Channel == DeliveryChannels.Email && d.Status == DeliveryStatus.Pending && d.CreatedAt < cutoff)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DeliveryStatus.Skipped), ct);

        var waiting = await (
                from d in db.NotificationDeliveries
                join n in db.Set<Notification>() on d.NotificationId equals n.Id
                join u in db.AppUsers on n.RecipientUserId equals u.Id
                where d.Channel == DeliveryChannels.Email && d.Status == DeliveryStatus.Pending
                orderby d.Attempts, d.Id
                select new { Delivery = d, n.Title, n.Body, u.Email, u.IsActive })
            .Take(50).ToListAsync(ct);

        var sent = 0;
        foreach (var item in waiting)
        {
            if (!item.IsActive)
            {
                item.Delivery.Status = DeliveryStatus.Skipped;
            }
            else
            {
                try
                {
                    await sender.SendAsync(item.Email, item.Title,
                        $"{item.Body}\n\nUltimate Fight Club X\nSve obavijesti vidiš u aplikaciji.", ct);
                    item.Delivery.Status = DeliveryStatus.Sent;
                    item.Delivery.SentAt = time.GetUtcNow();
                    item.Delivery.LastError = null;
                    sent++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    item.Delivery.Attempts++;
                    item.Delivery.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                    if (item.Delivery.Attempts >= MaxAttempts) item.Delivery.Status = DeliveryStatus.Failed;
                    log.LogWarning("E-mail delivery {Id} failed: {Error}", item.Delivery.Id, ex.GetType().Name);
                }
            }
            await db.SaveChangesAsync(ct);   // one at a time: a restart must not send the same message again
        }
        return sent;
    }
}
