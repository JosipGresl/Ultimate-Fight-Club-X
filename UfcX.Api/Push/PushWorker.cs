namespace UfcX.Api.Push;

/// <summary>Looks for waiting push messages every minute. Only started when push is set up.</summary>
public class PushWorker(IServiceScopeFactory scopes, ILogger<PushWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var sent = await scope.ServiceProvider.GetRequiredService<PushDispatcher>().RunAsync(stoppingToken);
                    if (sent > 0) log.LogInformation("{Count} push messages sent", sent);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Sending push messages failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // the app is shutting down
        }
    }
}
