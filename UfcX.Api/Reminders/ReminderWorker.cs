using Microsoft.EntityFrameworkCore;
using UfcX.Api.Data;

namespace UfcX.Api.Reminders;

/// <summary>
/// Wakes up every hour and runs the reminders for every club. The exact time does not matter, because a run
/// that finds nothing new changes nothing; an hourly check just means a restart or a missed hour is harmless.
/// </summary>
public class ReminderWorker(IServiceScopeFactory scopes, ILogger<ReminderWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
            do { await RunOnceAsync(stoppingToken); }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // the app is shutting down
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        List<long> clubIds;
        using (var scope = scopes.CreateScope())
            clubIds = await scope.ServiceProvider.GetRequiredService<UfcxDbContext>().Clubs.Select(c => c.Id).ToListAsync(ct);

        foreach (var clubId in clubIds)
        {
            try
            {
                using var scope = scopes.CreateScope();   // a fresh scope per club, so one failure cannot affect another
                var result = await scope.ServiceProvider.GetRequiredService<ReminderService>().RunAsync(clubId, ct);
                if (result.Created > 0) log.LogInformation("Reminders for club {ClubId}: {Created} created", clubId, result.Created);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Reminders failed for club {ClubId}", clubId);
            }
        }
    }
}
