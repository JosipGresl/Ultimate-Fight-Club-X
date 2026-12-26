using System.Net.Mail;

namespace UfcX.Api.Email;

public static class EmailSetup
{
    public static void AddClubEmail(this WebApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection(EmailOptions.Section);
        builder.Services.Configure<EmailOptions>(section);
        builder.Services.AddScoped<EmailDispatcher>();

        var options = section.Get<EmailOptions>() ?? new EmailOptions();
        if (string.IsNullOrWhiteSpace(options.Mode))
        {
            builder.Services.AddSingleton<IEmailSender, NoEmailSender>();
            return;
        }

        // A wrong setting stops the server now, not at the first message.
        if (options.Mode is not ("smtp" or "folder"))
            throw new InvalidOperationException("Email:Mode must be \"smtp\", \"folder\" or empty.");
        if (options.Mode == "folder" && builder.Environment.IsProduction())
            throw new InvalidOperationException("Email:Mode \"folder\" must not be used in production: the files contain invitation codes.");
        if (!MailAddress.TryCreate(options.From, out _))
            throw new InvalidOperationException("Email:From is not an e-mail address.");

        builder.Services.AddSingleton<IEmailSender, MailKitEmailSender>();
        builder.Services.AddHostedService<EmailWorker>();
    }
}
