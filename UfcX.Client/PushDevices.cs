namespace UfcX.Client;

public static class PushDeviceCalls
{
    public static Task RegisterPushDeviceAsync(this ApiClient api, string token, string platform, CancellationToken ct = default) =>
        api.PutAsync("api/me/push-devices", new { Token = token, Platform = platform }, ct);

    public static Task RemovePushDeviceAsync(this ApiClient api, string token, CancellationToken ct = default) =>
        api.PostAsync("api/me/push-devices/remove", new { Token = token }, ct);
}
