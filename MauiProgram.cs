using Microsoft.Extensions.Logging;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;
using Ultimate_Fight_Club_X.ViewModels;


namespace Ultimate_Fight_Club_X
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                });

#if DEBUG
    		builder.Logging.AddDebug();
#endif

            // Talking to the API: the address comes from ServerSettings, the token from secure storage
            builder.Services.AddSingleton<ServerSettings>();
            builder.Services.AddSingleton<ITokenStore, SecureTokenStore>();
            builder.Services.AddSingleton(sp => new ApiClient(
                new HttpClient(new ServerAddressHandler(sp.GetRequiredService<ServerSettings>()))
                {
                    BaseAddress = new Uri("http://server.invalid/"),   // replaced per request by ServerAddressHandler
                    Timeout = TimeSpan.FromSeconds(30)
                },
                sp.GetRequiredService<ITokenStore>()));
            builder.Services.AddSingleton<UserContext>();
            builder.Services.AddSingleton<PushService>();
            builder.Services.AddSingleton<AppNavigator>();
            builder.Services.AddTransient<ApiMembersViewModel>();
            builder.Services.AddTransient<ApiMembersPage>();
            builder.Services.AddTransient<ApiMemberDetailViewModel>();
            builder.Services.AddTransient<ApiMemberDetailPage>();
            builder.Services.AddTransient<ApiMemberFormViewModel>();
            builder.Services.AddTransient<ApiMemberFormPage>();
            builder.Services.AddTransient<ApiMemberDocumentsViewModel>();
            builder.Services.AddTransient<ApiMemberDocumentsPage>();
            builder.Services.AddTransient<ApiMemberAttendanceViewModel>();
            builder.Services.AddTransient<ApiMemberAttendancePage>();
            builder.Services.AddTransient<ApiAttendanceViewModel>();
            builder.Services.AddTransient<ApiAttendancePage>();
            builder.Services.AddTransient<ApiGroupsViewModel>();
            builder.Services.AddTransient<ApiGroupsPage>();
            builder.Services.AddTransient<ApiGroupDetailViewModel>();
            builder.Services.AddTransient<ApiGroupDetailPage>();
            builder.Services.AddTransient<ApiFeesViewModel>();
            builder.Services.AddTransient<ApiFeesPage>();
            builder.Services.AddTransient<ApiFeeDetailViewModel>();
            builder.Services.AddTransient<ApiFeeDetailPage>();
            builder.Services.AddTransient<ApiFeePlansViewModel>();
            builder.Services.AddTransient<ApiFeePlansPage>();
            builder.Services.AddTransient<ApiFeePlanFormViewModel>();
            builder.Services.AddTransient<ApiFeePlanFormPage>();
            builder.Services.AddTransient<ApiClubSettingsViewModel>();
            builder.Services.AddTransient<ApiClubSettingsPage>();
            builder.Services.AddTransient<ApiAccountsViewModel>();
            builder.Services.AddTransient<ApiAccountsPage>();
            builder.Services.AddTransient<ApiInvitationsViewModel>();
            builder.Services.AddTransient<ApiInvitationsPage>();
            builder.Services.AddTransient<ChangePasswordViewModel>();
            builder.Services.AddTransient<ChangePasswordPage>();
            builder.Services.AddTransient<ApiAuditLogViewModel>();
            builder.Services.AddTransient<ApiAuditLogPage>();
            builder.Services.AddTransient<ApiCompetitionsViewModel>();
            builder.Services.AddTransient<ApiCompetitionsPage>();
            builder.Services.AddTransient<ApiCompetitionFormViewModel>();
            builder.Services.AddTransient<ApiCompetitionFormPage>();
            builder.Services.AddTransient<ApiCompetitionDetailViewModel>();
            builder.Services.AddTransient<ApiCompetitionDetailPage>();
            builder.Services.AddTransient<ApiCompetitionEntryViewModel>();
            builder.Services.AddTransient<ApiCompetitionEntryPage>();
            builder.Services.AddTransient<ApiDashboardViewModel>();
            builder.Services.AddTransient<ApiDashboardPage>();
            builder.Services.AddTransient<ApiMenuViewModel>();
            builder.Services.AddTransient<ApiMenuPage>();
            builder.Services.AddTransient<LoginViewModel>();
            builder.Services.AddTransient<LoginPage>();
            builder.Services.AddTransient<AcceptInvitationViewModel>();
            builder.Services.AddTransient<AcceptInvitationPage>();
            builder.Services.AddTransient<MemberHomeViewModel>();
            builder.Services.AddTransient<MemberHomePage>();
            builder.Services.AddTransient<NotificationsViewModel>();
            builder.Services.AddTransient<NotificationsPage>();
            builder.Services.AddTransient<CompetitionsViewModel>();
            builder.Services.AddTransient<CompetitionsPage>();
            builder.Services.AddTransient<MemberTabsPage>();
            return builder.Build();
        }
    }
}
