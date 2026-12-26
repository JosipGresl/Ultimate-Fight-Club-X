namespace UfcX.Api.Email;

/// <summary>
/// Sends an invitation code right away. It cannot wait in the database like a notice: only the hash of the code is
/// stored. If sending fails the admin still has the code on screen and can send it by hand.
/// </summary>
public static class InvitationEmail
{
    public static async Task<bool> TrySendAsync(
        IEmailSender sender, ILogger log, string to, string code, DateTimeOffset expiresAt)
    {
        if (!sender.IsEnabled) return false;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await sender.SendAsync(to, "Pozivnica u aplikaciju Ultimate Fight Club X",
                "Pozvan si u aplikaciju kluba Ultimate Fight Club X.\n\n" +
                "U aplikaciji odaberi \"Imam pozivnicu\" i zalijepi ovaj kod:\n\n" +
                $"{code}\n\n" +
                $"Kod vrijedi do {expiresAt.UtcDateTime:dd.MM.yyyy.} Ako pozivnicu nisi očekivao, zanemari ovu poruku.",
                limit.Token);
            return sender.ReachesRecipient;
        }
        catch (Exception ex)
        {
            log.LogWarning("Invitation e-mail failed: {Error}", ex.GetType().Name);
            return false;
        }
    }
}
