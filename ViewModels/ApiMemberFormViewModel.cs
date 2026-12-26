using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Helpers;

namespace Ultimate_Fight_Club_X.ViewModels;

/// <summary>Adding a new member or changing an existing one (admins only; the buttons that lead here are hidden for others).</summary>
public partial class ApiMemberFormViewModel(ApiClient api) : ObservableObject, IQueryAttributable
{
    private long? _editing;

    [ObservableProperty] private string pageTitle = "Novi član";
    [ObservableProperty] private string fullName = "";
    [ObservableProperty] private string oib = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsMinor))]
    private DateTime dateOfBirth = DateTime.Today.AddYears(-18);
    [ObservableProperty] private DateTime joinedOn = DateTime.Today;
    [ObservableProperty] private IReadOnlyList<string> categories = MemberCategories.All;
    [ObservableProperty] private string? selectedCategory;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsNotBusy))] private bool isBusy;

    public bool IsNotBusy => !IsBusy;
    public bool IsMinor => DateOfBirth > DateTime.Today.AddYears(-18);

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("memberId", out var value))
            _ = LoadForEditAsync(Convert.ToInt64(value));
    }

    private async Task LoadForEditAsync(long id)
    {
        try
        {
            var member = await api.GetMemberAsync(id);
            _editing = id;
            PageTitle = "Uredi člana";
            FullName = member.FullName;
            Oib = member.Oib ?? "";
            if (member.DateOfBirth is { } dob) DateOfBirth = dob.ToDateTime(TimeOnly.MinValue);
            JoinedOn = member.JoinedOn.ToDateTime(TimeOnly.MinValue);
            Categories = MemberCategories.Including(member.MembershipCategory);   // before the selection
            SelectedCategory = member.MembershipCategory;
        }
        catch (ApiException ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        ErrorMessage = "";

        var dob = DateOnly.FromDateTime(DateOfBirth);
        var joined = DateOnly.FromDateTime(JoinedOn);

        var problem = MemberRules.ValidateForm(FullName, dob, joined, DateOnly.FromDateTime(DateTime.Today));
        if (problem is null && !string.IsNullOrWhiteSpace(Oib) && !OibValidator.IsValid(Oib.Trim()))
            problem = "OIB nije ispravan (mora imati 11 znamenki).";
        if (problem is not null)
        {
            ErrorMessage = problem;
            return;
        }

        var request = new SaveMemberRequest(
            FullName.Trim(), dob, string.IsNullOrWhiteSpace(Oib) ? null : Oib.Trim(), joined, SelectedCategory);

        IsBusy = true;
        try
        {
            if (_editing is { } id) await api.UpdateMemberAsync(id, request);
            else await api.CreateMemberAsync(request);

            await Shell.Current.GoToAsync("..");
        }
        catch (ApiException ex)
        {
            ErrorMessage = MemberRules.Describe(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
