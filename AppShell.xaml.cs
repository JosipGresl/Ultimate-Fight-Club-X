namespace Ultimate_Fight_Club_X
{
    public partial class AppShell : Shell
    {
        public AppShell()
        {
            InitializeComponent();
            Routing.RegisterRoute("apimember", typeof(ApiMemberDetailPage));
            Routing.RegisterRoute("apimemberform", typeof(ApiMemberFormPage));
            Routing.RegisterRoute("apimemberdocuments", typeof(ApiMemberDocumentsPage));
            Routing.RegisterRoute("apimemberattendance", typeof(ApiMemberAttendancePage));
            Routing.RegisterRoute("apigroups", typeof(ApiGroupsPage));
            Routing.RegisterRoute("apigroup", typeof(ApiGroupDetailPage));
            Routing.RegisterRoute("apifee", typeof(ApiFeeDetailPage));
            Routing.RegisterRoute("apifeeplans", typeof(ApiFeePlansPage));
            Routing.RegisterRoute("apifeeplanform", typeof(ApiFeePlanFormPage));
            Routing.RegisterRoute("apiclubsettings", typeof(ApiClubSettingsPage));
            Routing.RegisterRoute("apiaccounts", typeof(ApiAccountsPage));
            Routing.RegisterRoute("apiinvitations", typeof(ApiInvitationsPage));
            Routing.RegisterRoute("apichangepassword", typeof(ChangePasswordPage));
            Routing.RegisterRoute("apiauditlog", typeof(ApiAuditLogPage));
            Routing.RegisterRoute("apinotifications", typeof(NotificationsPage));
            Routing.RegisterRoute("apicompetitions", typeof(ApiCompetitionsPage));
            Routing.RegisterRoute("apicompetition", typeof(ApiCompetitionDetailPage));
            Routing.RegisterRoute("apicompetitionform", typeof(ApiCompetitionFormPage));
            Routing.RegisterRoute("apicompetitionentry", typeof(ApiCompetitionEntryPage));
        }
    }
}
