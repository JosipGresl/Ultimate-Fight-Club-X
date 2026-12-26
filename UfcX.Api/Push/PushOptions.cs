namespace UfcX.Api.Push;

/// <summary>
/// Keys for the two push services. Android goes through Firebase (FCM), iOS straight to Apple (APNs).
/// Each is off while its key file is not set. The files are secrets and never committed.
/// </summary>
public class PushOptions
{
    public const string Section = "Push";

    public string FcmServiceAccountFile { get; set; } = "";

    public string ApnsKeyFile { get; set; } = "";
    public string ApnsKeyId { get; set; } = "";
    public string ApnsTeamId { get; set; } = "";
    public string ApnsBundleId { get; set; } = "com.josipgresl.ufcx";
    /// <summary>True for an app built from a developer's Mac, false for one from TestFlight or the App Store.</summary>
    public bool ApnsSandbox { get; set; }
}
