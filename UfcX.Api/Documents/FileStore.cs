using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using UfcX.Core.Documents;

namespace UfcX.Api.Documents;

public class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>Folder for uploaded scans. Outside the repository; relative paths start at the app's folder.</summary>
    public string Root { get; set; } = "App_Data/files";

    /// <summary>
    /// 32 random bytes in base64 (openssl rand -base64 32). Without it scans are stored as they are, which is allowed
    /// only outside production. Losing the key means losing every scan: keep a copy away from the server.
    /// </summary>
    public string? EncryptionKey { get; set; }
}

/// <summary>Where the bytes of uploaded scans live. The database only stores the key.</summary>
public interface IFileStore
{
    Task SaveAsync(string key, byte[] content, CancellationToken ct);
    Task<Stream?> OpenReadAsync(string key, CancellationToken ct);
    Task DeleteAsync(string key, CancellationToken ct);
}

/// <summary>Stores files in a folder on disk. Later it can be replaced by cloud storage without touching the endpoints.</summary>
public partial class LocalFileStore : IFileStore
{
    private readonly string _root;
    private readonly ScanCipher? _cipher;

    public LocalFileStore(IOptions<StorageOptions> options, IHostEnvironment environment)
    {
        var root = options.Value.Root;
        _root = Path.GetFullPath(Path.IsPathRooted(root) ? root : Path.Combine(environment.ContentRootPath, root));

        var key = options.Value.EncryptionKey;
        if (!string.IsNullOrWhiteSpace(key)) _cipher = ScanCipher.FromBase64(key);
        else if (environment.IsProduction())
            throw new InvalidOperationException("Storage:EncryptionKey is not set. Scans are health data and must be encrypted in production.");
    }

    // The keys are made by the server (club/member/random), never from user input; this is the second lock on the door.
    [GeneratedRegex(@"^\d+/\d+/[0-9a-f]{32}$")]
    private static partial Regex KeyPattern();

    private string PathFor(string key)
    {
        if (!KeyPattern().IsMatch(key)) throw new ArgumentException("Invalid storage key.", nameof(key));
        var full = Path.GetFullPath(Path.Combine(_root, key));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Invalid storage key.", nameof(key));
        return full;
    }

    public async Task SaveAsync(string key, byte[] content, CancellationToken ct)
    {
        var path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, _cipher is null ? content : _cipher.Encrypt(content, key), ct);
    }

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken ct)
    {
        // A key this store would never have made (for example a row from the demo data) has no file:
        // that is "not found", not a crash. Saving and deleting stay strict.
        if (!KeyPattern().IsMatch(key)) return null;

        var path = PathFor(key);
        if (!File.Exists(path)) return null;

        // A scan is at most 20 MB, so it is read whole: nothing is handed over before all of it was checked.
        var file = await File.ReadAllBytesAsync(path, ct);
        if (!ScanCipher.IsEncrypted(file)) return new MemoryStream(file, writable: false);   // stored before encryption was switched on
        if (_cipher is null) throw new InvalidOperationException("The scan is encrypted, but Storage:EncryptionKey is not set.");
        return new MemoryStream(_cipher.Decrypt(file, key), writable: false);
    }

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        var path = PathFor(key);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }
}
