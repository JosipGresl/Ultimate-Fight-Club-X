namespace UfcX.Api.Email;

/// <summary>
/// Where e-mail goes. "Mode" is empty (nothing is sent), "folder" (every message is written to a file, for trying it
/// out without a mail account; never in production) or "smtp". Passwords come from user-secrets or .env.
/// </summary>
public class EmailOptions
{
    public const string Section = "Email";

    public string Mode { get; set; } = "";
    public string Host { get; set; } = "smtp.gmail.com";
    public int Port { get; set; } = 587;
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    public string From { get; set; } = "";
    public string FromName { get; set; } = "Ultimate Fight Club X";
    /// <summary>When set, every message goes to this address instead: for testing with made-up accounts.</summary>
    public string RedirectTo { get; set; } = "";
    public string Folder { get; set; } = "App_Data/mail";
}
