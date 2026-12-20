using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

public class DocumentItem
{
    public long Id { get; init; }
    public string Kind { get; init; } = "";
    public string Line { get; init; } = "";
}

/// <summary>
/// The medical exam and the consent of one member. Staff record them by photographing or picking the scan;
/// only an admin can open the scans afterwards (they are health data), a trainer sees whether they are in order.
/// </summary>
public partial class ApiMemberDocumentsViewModel(ApiClient api, UserContext user) : ObservableObject, IQueryAttributable
{
    private long _memberId;
    private string _requiredKind = "member";

    public ObservableCollection<DocumentItem> Documents { get; } = new();

    /// <summary>The latest date the date pickers allow: a medical exam or a signature cannot be in the future.</summary>
    public DateTime Today => DateTime.Today;

    [ObservableProperty] private string fullName = "";
    [ObservableProperty] private string medicalText = "";
    [ObservableProperty] private Color medicalColor = Colors.Gray;
    [ObservableProperty] private string consentText = "";
    [ObservableProperty] private Color consentColor = Colors.Gray;
    [ObservableProperty] private DateTime performedOn = DateTime.Today;
    [ObservableProperty] private DateTime signedOn = DateTime.Today;
    [ObservableProperty] private string signedByName = "";
    [ObservableProperty] private bool needsSignerName;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CannotOpenScans))] private bool canOpenScans;
    [ObservableProperty] private bool noDocuments;
    [ObservableProperty] private bool canRevokeConsent;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private string infoMessage = "";
    [ObservableProperty] private bool isRefreshing;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsNotBusy))] private bool isBusy;

    public bool IsNotBusy => !IsBusy;
    public bool CannotOpenScans => !CanOpenScans;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("memberId", out var value))
        {
            _memberId = Convert.ToInt64(value);
            _ = LoadAsync();
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        await ReloadAsync();
    }

    /// <summary>Reads the screen again without wiping an error that an action has just set.</summary>
    private async Task ReloadAsync()
    {
        if (_memberId == 0) return;

        IsRefreshing = true;
        try
        {
            var member = await api.GetMemberAsync(_memberId);
            var status = await api.GetDocumentsAsync(_memberId);

            FullName = member.FullName;

            var medical = DocumentTexts.Medical(status.MedicalStanding, status.MedicalValidUntil, status.MedicalDaysLeft);
            MedicalText = medical.Text;
            MedicalColor = ToneColors.For(medical.Tone);

            _requiredKind = status.ConsentRequiredKind;
            NeedsSignerName = _requiredKind == "guardian";
            var consent = DocumentTexts.Consent(_requiredKind, status.ConsentPresent, status.ConsentSignedOn);
            ConsentText = consent.Text;
            ConsentColor = ToneColors.For(consent.Tone);
            CanRevokeConsent = RecordTexts.CanRevokeConsent(user.IsAdmin, status.ConsentPresent);

            CanOpenScans = DocumentTexts.CanOpenScans(user.IsAdmin);
            Documents.Clear();
            foreach (var document in status.Documents)
                Documents.Add(new DocumentItem { Id = document.Id, Kind = document.Kind, Line = DocumentTexts.DocumentLine(document, TimeZoneInfo.Local) });
            NoDocuments = CanOpenScans && Documents.Count == 0;
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }

    // ----- recording a medical exam or a consent -----------------------------------------------

    [RelayCommand] private Task MedicalFromCameraAsync() => UploadMedicalAsync(TakePhotoAsync);
    [RelayCommand] private Task MedicalFromFileAsync() => UploadMedicalAsync(PickFileAsync);
    [RelayCommand] private Task ConsentFromCameraAsync() => UploadConsentAsync(TakePhotoAsync);
    [RelayCommand] private Task ConsentFromFileAsync() => UploadConsentAsync(PickFileAsync);

    private async Task UploadMedicalAsync(Func<Task<PickedFile?>> pick)
    {
        if (IsBusy) return;
        await RunAsync(async () =>
        {
            var file = await pick();
            if (file is null) return;   // the person closed the camera or the file list

            await api.UploadMedicalExamAsync(_memberId, DateOnly.FromDateTime(PerformedOn), file);
            InfoMessage = "Liječnički pregled je spremljen.";
        });
    }

    private async Task UploadConsentAsync(Func<Task<PickedFile?>> pick)
    {
        if (IsBusy) return;

        var nameError = DocumentTexts.ConsentNameError(_requiredKind, SignedByName);
        if (nameError is not null)
        {
            InfoMessage = "";
            ErrorMessage = nameError;
            return;
        }

        await RunAsync(async () =>
        {
            var file = await pick();
            if (file is null) return;

            await api.UploadConsentAsync(_memberId, _requiredKind, DateOnly.FromDateTime(SignedOn), SignedByName, file);
            SignedByName = "";
            InfoMessage = "Suglasnost je spremljena.";
        });
    }

    private static async Task<PickedFile?> TakePhotoAsync()
    {
        if (!MediaPicker.Default.IsCaptureSupported) throw new FeatureNotSupportedException();

        var photo = await MediaPicker.Default.CapturePhotoAsync();
        return photo is null ? null : await ReadAsync(photo);
    }

    private static async Task<PickedFile?> PickFileAsync()
    {
        var picked = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Odaberi sken", FileTypes = ScanTypes });
        return picked is null ? null : await ReadAsync(picked);
    }

    private static readonly FilePickerFileType ScanTypes = new(new Dictionary<DevicePlatform, IEnumerable<string>>
    {
        [DevicePlatform.Android] = new[] { "application/pdf", "image/*" },
        [DevicePlatform.WinUI] = new[] { ".pdf", ".jpg", ".jpeg", ".png", ".webp", ".heic" },
        [DevicePlatform.iOS] = new[] { "com.adobe.pdf", "public.image" },
        [DevicePlatform.MacCatalyst] = new[] { "com.adobe.pdf", "public.image" }
    });

    private static async Task<PickedFile> ReadAsync(FileResult file)
    {
        await using var stream = await file.OpenReadAsync();
        // A far too big file is refused before it is read into memory.
        if (stream.CanSeek && stream.Length > DocumentTexts.MaxSizeBytes)
            throw new ApiException(HttpStatusCode.BadRequest, "Datoteka je veća od 20 MB.");

        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        return new PickedFile(file.FileName, memory.ToArray());
    }

    // ----- opening a scan (admin) ---------------------------------------------------------------

    [RelayCommand]
    private async Task OpenAsync(DocumentItem? item)
    {
        if (item is null || IsBusy) return;

        await RunAsync(async () =>
        {
            var file = await api.DownloadDocumentAsync(item.Id);

            // The scan goes to the app's private cache, and the one opened before it is removed.
            var folder = Path.Combine(FileSystem.CacheDirectory, "scans");
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            Directory.CreateDirectory(folder);

            var path = Path.Combine(folder, CacheName(file));
            await File.WriteAllBytesAsync(path, file.Content);
            await Launcher.Default.OpenAsync(new OpenFileRequest(file.FileName, new ReadOnlyFile(path, file.ContentType)));
        });
    }

    /// <summary>A file name the phone accepts, and with an extension so the right app is offered to open it.</summary>
    private static string CacheName(DownloadedFile file)
    {
        var name = string.Concat(file.FileName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (Path.HasExtension(name)) return name;
        return name + file.ContentType switch
        {
            "application/pdf" => ".pdf",
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            "image/heic" => ".heic",
            _ => ""
        };
    }

    // ----- taking back (admin) --------------------------------------------------------------------

    /// <summary>Deletes a scan that was uploaded by mistake. What rested on it (the exam, the consent) goes with it.</summary>
    [RelayCommand]
    private async Task DeleteAsync(DocumentItem? item)
    {
        if (item is null || IsBusy) return;
        if (!await Shell.Current.DisplayAlert("Brisanje skena", RecordTexts.DeleteConfirm(item.Kind), "Obriši", "Odustani")) return;

        await RunAsync(async () =>
        {
            await api.DeleteDocumentAsync(item.Id);
            InfoMessage = "Sken je obrisan.";
        });
    }

    /// <summary>The member withdraws consent: it ends today, the scans stay.</summary>
    [RelayCommand]
    private async Task RevokeConsentAsync()
    {
        if (IsBusy) return;
        if (!await Shell.Current.DisplayAlert("Povlačenje suglasnosti", RecordTexts.RevokeConfirm(FullName), "Povuci", "Odustani")) return;

        await RunAsync(async () =>
        {
            await api.RevokeConsentsAsync(_memberId);
            InfoMessage = "Suglasnost je povučena.";
        });
    }

    /// <summary>Runs one action with the busy indicator, shows what went wrong in words, and reloads the screen.</summary>
    private async Task RunAsync(Func<Task> work)
    {
        ErrorMessage = "";
        InfoMessage = "";
        IsBusy = true;
        try { await work(); }
        catch (ApiException ex) { ErrorMessage = MemberRules.Describe(ex); }
        catch (PermissionException) { ErrorMessage = "Aplikacija nema dopuštenje za kameru. Dopusti ga u postavkama telefona."; }
        catch (FeatureNotSupportedException) { ErrorMessage = "Kamera nije dostupna na ovom uređaju. Odaberi datoteku."; }
        catch (IOException) { ErrorMessage = "Datoteku nije moguće pročitati ili spremiti."; }
        finally { IsBusy = false; }

        await ReloadAsync();
    }
}
