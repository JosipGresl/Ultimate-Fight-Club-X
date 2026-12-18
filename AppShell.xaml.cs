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
            Routing.RegisterRoute("apigroups", typeof(ApiGroupsPage));
            Routing.RegisterRoute("apigroup", typeof(ApiGroupDetailPage));
            Routing.RegisterRoute("apifee", typeof(ApiFeeDetailPage));
        }
    }
}
