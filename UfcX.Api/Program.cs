using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using UfcX.Api;
using UfcX.Api.Audit;
using UfcX.Api.Auth;
using UfcX.Api.Clubs;
using UfcX.Api.Competitions;
using UfcX.Api.Dashboard;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Api.Documents;
using UfcX.Api.Email;
using UfcX.Api.Fees;
using UfcX.Api.Groups;
using UfcX.Api.Me;
using UfcX.Api.Members;
using UfcX.Api.Payments;
using UfcX.Api.Push;
using UfcX.Api.Reminders;
using UfcX.Api.Setup;
using UfcX.Core.Auth;

var builder = WebApplication.CreateBuilder(args);

// Demo accounts with a published password: only ever on a developer's own machine.
var devSeed = builder.Configuration.GetValue<bool>(DevSeed.ConfigKey);
if (devSeed && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException($"{DevSeed.ConfigKey} may only be used in the Development environment.");

builder.Services.AddDbContext<UfcxDbContext>(o => o
    .UseNpgsql(builder.Configuration.GetConnectionString("Default"))
    .UseSnakeCaseNamingConvention());

builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.Section))
    .Validate(o => Encoding.UTF8.GetByteCount(o.SigningKey) >= 32, "Jwt:SigningKey mora imati najmanje 32 bajta.")
    .ValidateOnStart();

var jwt = builder.Configuration.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;   // keep "sub", "role" etc. as written in the token
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = jwt.Issuer,
            ValidateAudience = true, ValidAudience = jwt.Audience,
            ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            NameClaimType = AuthClaims.Name,
            RoleClaimType = AuthClaims.Role
        };
        o.Events = new JwtBearerEvents
        {
            // Checked on every call: a deactivated account, a changed password or a changed role stops the token at once,
            // not when it runs out. The app then renews the token, or asks the person to sign in.
            OnTokenValidated = async context =>
            {
                var db = context.HttpContext.RequestServices.GetRequiredService<UfcxDbContext>();
                var ct = context.HttpContext.RequestAborted;
                var principal = context.Principal;
                if (!long.TryParse(principal?.FindFirst(AuthClaims.UserId)?.Value, out var userId) ||
                    !long.TryParse(principal?.FindFirst(AuthClaims.ClubId)?.Value, out var clubId) ||
                    !int.TryParse(principal?.FindFirst(AuthClaims.TokenVersion)?.Value, out var version))
                {
                    context.Fail("The token is incomplete.");
                    return;
                }

                if (!await db.AppUsers.AsNoTracking().AnyAsync(u => u.Id == userId && u.IsActive && u.TokenVersion == version, ct))
                {
                    context.Fail("The token no longer counts.");
                    return;
                }

                var roles = await db.ClubUserRoles.AsNoTracking()
                    .Where(r => r.UserId == userId && r.ClubId == clubId).Select(r => r.Role).ToListAsync(ct);
                if (!roles.ToHashSet().SetEquals(principal!.GetRoles()))
                    context.Fail("The roles have changed.");
            }
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Admin", p => p.RequireAuthenticatedUser().RequireRole(ClubRoles.Admin))
    .AddPolicy("Staff", p => p.RequireAuthenticatedUser().RequireRole(ClubRoles.Admin, ClubRoles.Trainer));

var permits = builder.Configuration.GetValue("RateLimiting:AuthPermitsPerMinute", 10);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
        LoginThrottle.NormalizeAddress(http.Connection.RemoteIpAddress),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("refresh", http => RateLimitPartition.GetFixedWindowLimiter(
        LoginThrottle.NormalizeAddress(http.Connection.RemoteIpAddress),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = permits * 12, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection(StorageOptions.Section));
builder.Services.AddSingleton<IFileStore, LocalFileStore>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp => new LoginThrottle(sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddScoped<ReminderService>();

// Online card payments. Nothing is enabled unless a provider is named in the configuration.
var paymentProvider = builder.Configuration["Payments:Provider"];
if (!string.IsNullOrWhiteSpace(paymentProvider))
{
    if (paymentProvider == "fake")
    {
        if (builder.Environment.IsProduction())
            throw new InvalidOperationException("The fake payment provider must not be used in production.");
        var webhookSecret = builder.Configuration["Payments:WebhookSecret"];
        if (string.IsNullOrWhiteSpace(webhookSecret))
            throw new InvalidOperationException("Payments:WebhookSecret is not set.");
        builder.Services.AddSingleton<IPaymentProvider>(new FakePaymentProvider(webhookSecret));
    }
    else
    {
        throw new InvalidOperationException($"Unknown payment provider: {paymentProvider}");
    }
}
builder.Services.AddHostedService<ReminderWorker>();
builder.AddClubEmail();
builder.AddClubPush();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddScoped<SessionService>();
builder.Services.AddProblemDetails();

var app = builder.Build();

// "dotnet UfcX.Api.dll create-admin ..." does one job and ends; the web server does not start.
if (AdminCommands.IsCommand(args))
    return await AdminCommands.RunAsync(args, app.Services, Console.Out);

app.Services.GetRequiredService<IFileStore>();   // a missing or wrong key stops the server now, not at the first upload

if (devSeed)
{
    using var seedScope = app.Services.CreateScope();
    await DevSeed.RunAsync(seedScope.ServiceProvider);
}

app.UseTrustedProxy();   // first: everything after it sees the caller's real address
app.UseExceptionHandler();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UsePasswordChangeGate();

app.MapGet("/health", async (UfcxDbContext db) =>
    await db.Database.CanConnectAsync()
        ? Results.Ok(new { status = "ok" })
        : Results.Problem("Database is not reachable"));
app.MapAuthEndpoints();
app.MapInvitationEndpoints();
app.MapAccountEndpoints();
app.MapAuditEndpoints();
app.MapMemberEndpoints();
app.MapMemberAccountEndpoints();
app.MapMemberAnonymizationEndpoints();
app.MapGroupEndpoints();
app.MapGroupMembershipEndpoints();
app.MapFeeEndpoints();
app.MapClubSettingsEndpoints();
app.MapDocumentEndpoints();
app.MapReminderEndpoints();
app.MapPaymentEndpoints();
app.MapCompetitionEndpoints();
app.MapMeEndpoints();
app.MapPushDeviceEndpoints();
app.MapDashboardEndpoints();

app.Run();
return 0;

public partial class Program;
