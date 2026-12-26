namespace UfcX.Api.Push;

public static class PushSetup
{
    public static void AddClubPush(this WebApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection(PushOptions.Section);
        builder.Services.Configure<PushOptions>(section);

        var options = section.Get<PushOptions>() ?? new PushOptions();
        if (options.FcmServiceAccountFile.Length == 0 && options.ApnsKeyFile.Length == 0) return;

        builder.Services.AddSingleton<IPushSender, PushSender>();
        builder.Services.AddScoped<PushDispatcher>();
        builder.Services.AddHostedService<PushWorker>();
    }
}
