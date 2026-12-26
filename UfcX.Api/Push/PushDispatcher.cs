using Microsoft.EntityFrameworkCore;
using UfcX.Api.Data;
using UfcX.Api.Domain;

namespace UfcX.Api.Push;

/// <summary>
/// Sends the push messages that are waiting, to every device of the recipient. Works like EmailDispatcher:
/// what cannot be sent stays pending and is tried again.
/// </summary>
public class PushDispatcher(UfcxDbContext db, IPushSender sender, TimeProvider time, ILogger<PushDispatcher> log)
{
    public const int MaxAttempts = 100;
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(3);

    public async Task<int> RunAsync(CancellationToken ct)
    {
        var cutoff = time.GetUtcNow() - MaxAge;
        await db.NotificationDeliveries
            .Where(d => d.Channel == DeliveryChannels.Push && d.Status == DeliveryStatus.Pending && d.CreatedAt < cutoff)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DeliveryStatus.Skipped), ct);

        var waiting = await (
                from d in db.NotificationDeliveries
                join n in db.Set<Notification>() on d.NotificationId equals n.Id
                join u in db.AppUsers on n.RecipientUserId equals u.Id
                where d.Channel == DeliveryChannels.Push && d.Status == DeliveryStatus.Pending
                orderby d.Attempts, d.Id
                select new { Delivery = d, n.Title, n.Body, UserId = u.Id, u.IsActive })
            .Take(50).ToListAsync(ct);

        var sent = 0;
        foreach (var item in waiting)
        {
            var devices = item.IsActive
                ? await db.PushDevices.Where(x => x.UserId == item.UserId && x.IsActive).ToListAsync(ct)
                : [];
            var reached = false;
            string? error = null;

            foreach (var device in devices.Where(x => sender.Supports(x.Platform)))
            {
                try
                {
                    if (await sender.SendAsync(device.Platform, device.Token, item.Title, item.Body, ct) == PushResult.Sent)
                        reached = true;
                    else
                        device.IsActive = false;   // the app was removed from that phone
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    error = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                    log.LogWarning("Push delivery {Id} failed: {Error}", item.Delivery.Id, ex.GetType().Name);
                }
            }

            if (reached)
            {
                item.Delivery.Status = DeliveryStatus.Sent;
                item.Delivery.SentAt = time.GetUtcNow();
                item.Delivery.LastError = null;
                sent++;
            }
            else if (error is not null)
            {
                item.Delivery.Attempts++;
                item.Delivery.LastError = error;
                if (item.Delivery.Attempts >= MaxAttempts) item.Delivery.Status = DeliveryStatus.Failed;
            }
            else
            {
                item.Delivery.Status = DeliveryStatus.Skipped;   // no phone to send to
            }
            await db.SaveChangesAsync(ct);
        }
        return sent;
    }
}
