using System.Net;
using System.Net.Sockets;

namespace UfcX.Core.Auth;

/// <summary>
/// Slows down password guessing. Two counters, because each alone has a hole:
/// - per account AND address, strict: someone guessing one account from one place is stopped after a few tries, and the
///   real owner at another address is not affected;
/// - per account, wide: guessing one account from many addresses is stopped too.
/// The limit per address alone (any account) is the ASP.NET rate limiter's job. The counters live in memory: there is
/// one server, and a restart that forgets fifteen minutes of failures does no harm.
/// </summary>
public class LoginThrottle(TimeProvider time, int perAccountAndAddress = 5, int perAccount = 50)
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private const int MaxEntries = 20_000;   // so that made-up addresses cannot fill the memory

    private sealed class Counter
    {
        public int Failures;
        public DateTimeOffset Since;
    }

    private readonly Dictionary<string, Counter> _counters = [];
    private readonly Lock _lock = new();

    /// <summary>How long to wait before the next attempt, or null when it may go ahead.</summary>
    public TimeSpan? MustWait(string account, IPAddress? address)
    {
        lock (_lock)
        {
            var a = Remaining(PairKey(account, address), perAccountAndAddress);
            var b = Remaining(AccountKey(account), perAccount);
            return a is null ? b : b is null ? a : a > b ? a : b;
        }
    }

    public void Failed(string account, IPAddress? address)
    {
        lock (_lock)
        {
            Add(PairKey(account, address));
            Add(AccountKey(account));
        }
    }

    /// <summary>The right password clears the strict counter of this address only, not what others are doing.</summary>
    public void Succeeded(string account, IPAddress? address)
    {
        lock (_lock) _counters.Remove(PairKey(account, address));
    }

    /// <summary>One person usually has a whole /64 of IPv6 addresses, so those count as one.</summary>
    public static string NormalizeAddress(IPAddress? address)
    {
        if (address is null) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }

    private static string AccountKey(string account) => account.Trim().ToLowerInvariant();
    private static string PairKey(string account, IPAddress? address) => $"{AccountKey(account)}\n{NormalizeAddress(address)}";

    private TimeSpan? Remaining(string key, int limit)
    {
        if (!_counters.TryGetValue(key, out var c) || c.Failures < limit) return null;
        var left = c.Since + Window - time.GetUtcNow();
        return left > TimeSpan.Zero ? left : null;
    }

    private void Add(string key)
    {
        var now = time.GetUtcNow();
        if (_counters.TryGetValue(key, out var c) && c.Since + Window > now) { c.Failures++; return; }

        if (_counters.Count >= MaxEntries) Shrink(now);
        _counters[key] = new Counter { Failures = 1, Since = now };
    }

    private void Shrink(DateTimeOffset now)
    {
        foreach (var key in _counters.Where(p => p.Value.Since + Window <= now).Select(p => p.Key).ToList()) _counters.Remove(key);
        if (_counters.Count < MaxEntries) return;
        // Still full: the ones with the fewest failures go first, so an account under attack stays protected.
        foreach (var key in _counters.OrderBy(p => p.Value.Failures).Take(MaxEntries / 2).Select(p => p.Key).ToList()) _counters.Remove(key);
    }
}
