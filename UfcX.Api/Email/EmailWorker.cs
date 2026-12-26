namespace UfcX.Api.Email;

/// <summary>Looks for waiting e-mails every few minutes. Only started when e-mail is switched on.</summary>
public class EmailWorker(IServiceScopeFactory scopes, ILogger<EmailWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken);   // after the first reminder run
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var sent = await scope.ServiceProvider.GetRequiredService<EmailDispatcher>().RunAsync(stoppingToken);
                    if (sent > 0) log.LogInformation("{Count} e-mails sent", sent);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Sending e-mail failed");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // the app is shutting down
        }
    }
}
