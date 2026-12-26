using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace UfcX.Api.Email;

public interface IEmailSender
{
    bool IsEnabled { get; }
    /// <summary>True only when a message really goes to the address it was written for.</summary>
    bool ReachesRecipient { get; }
    Task SendAsync(string to, string subject, string text, CancellationToken ct);
}

/// <summary>Used while e-mail is switched off, so the rest of the code does not have to care.</summary>
public sealed class NoEmailSender : IEmailSender
{
    public bool IsEnabled => false;
    public bool ReachesRecipient => false;
    public Task SendAsync(string to, string subject, string text, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>Sends through an SMTP server (MailKit), or writes .eml files in "folder" mode.</summary>
public sealed class MailKitEmailSender(IOptions<EmailOptions> options, IHostEnvironment environment) : IEmailSender
{
    private readonly EmailOptions _options = options.Value;

    public bool IsEnabled => true;
    public bool ReachesRecipient => _options.Mode == "smtp" && _options.RedirectTo.Length == 0;

    public async Task SendAsync(string to, string subject, string text, CancellationToken ct)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_options.FromName, _options.From));
        message.To.Add(MailboxAddress.Parse(_options.RedirectTo.Length > 0 ? _options.RedirectTo : to));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = text };

        if (_options.Mode == "folder")
        {
            var folder = Path.Combine(environment.ContentRootPath, _options.Folder);
            Directory.CreateDirectory(folder);
            await message.WriteToAsync(Path.Combine(folder, $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.eml"), ct);
            return;
        }

        using var client = new SmtpClient { Timeout = 15_000 };
        // STARTTLS is required: the password is never sent over an open connection.
        var security = _options.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        await client.ConnectAsync(_options.Host, _options.Port, security, ct);
        if (_options.User.Length > 0)
            await client.AuthenticateAsync(_options.User, _options.Password, ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
    }
}
