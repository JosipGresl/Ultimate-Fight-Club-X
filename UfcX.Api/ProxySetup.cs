using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;   // HttpOverrides has an older class with the same name

namespace UfcX.Api;

/// <summary>
/// Behind a reverse proxy (Caddy, Cloudflare Tunnel) every request comes from the proxy's address. The proxy writes the
/// real one into X-Forwarded-For. That header is only believed when the request comes from a network named in
/// Proxy:TrustedNetworks: anyone else could write any address there and get around the limits.
/// </summary>
public static class ProxySetup
{
    public const string ConfigKey = "Proxy:TrustedNetworks";

    /// <summary>"172.30.0.0/24, 10.0.0.5/32" into networks. A typing mistake stops the server instead of being ignored.</summary>
    public static IReadOnlyList<IPNetwork> Parse(string? setting) =>
        (setting ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(text => IPNetwork.TryParse(text, out var network)
                ? network
                : throw new InvalidOperationException($"{ConfigKey}: '{text}' is not a network such as 172.30.0.0/24."))
            .ToList();

    public static void UseTrustedProxy(this WebApplication app)
    {
        var networks = Parse(app.Configuration[ConfigKey]);
        if (networks.Count == 0) return;   // no proxy: the header is ignored

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1   // one proxy in front: only the last address in the list was written by it
        };
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var network in networks) options.KnownIPNetworks.Add(network);
        app.UseForwardedHeaders(options);
    }
}
