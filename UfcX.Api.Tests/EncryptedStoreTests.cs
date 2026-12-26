using System.Security.Cryptography;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using UfcX.Api.Documents;

namespace UfcX.Api.Tests;

/// <summary>What is really on the disk. No database or server is needed.</summary>
public class EncryptedStoreTests
{
    private sealed class Host(string root, string environment) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environment;
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ufcx-store-" + Guid.NewGuid().ToString("N"));
    private static readonly string Key = $"1/2/{new string('a', 32)}";
    private static readonly byte[] Scan = [0xFF, 0xD8, 0xFF, 1, 2, 3, 4, 5, 6, 7];

    private static string NewSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private LocalFileStore Store(string? secret, string environment = "Development") =>
        new(Options.Create(new StorageOptions { Root = _root, EncryptionKey = secret }), new Host(_root, environment));

    private static async Task<byte[]> ReadAsync(IFileStore store)
    {
        await using var stream = await store.OpenReadAsync(Key, CancellationToken.None);
        using var memory = new MemoryStream();
        await stream!.CopyToAsync(memory);
        return memory.ToArray();
    }

    [Fact]
    public async Task The_disk_holds_noise_and_the_store_gives_back_the_scan()
    {
        var store = Store(NewSecret());
        await store.SaveAsync(Key, Scan, CancellationToken.None);

        var onDisk = await File.ReadAllBytesAsync(Path.Combine(_root, Key));
        Assert.False(onDisk.AsSpan().IndexOf(Scan) >= 0);
        Assert.Equal(Scan, await ReadAsync(store));
        Directory.Delete(_root, true);
    }

    [Fact]
    public async Task Scans_from_before_encryption_still_open()
    {
        await Store(null).SaveAsync(Key, Scan, CancellationToken.None);

        Assert.Equal(Scan, await ReadAsync(Store(NewSecret())));
        Directory.Delete(_root, true);
    }

    [Fact]
    public void Production_does_not_start_without_a_key()
    {
        Assert.Throws<InvalidOperationException>(() => Store(null, "Production"));
        Assert.Throws<InvalidOperationException>(() => Store("too-short", "Production"));
        Assert.NotNull(Store(NewSecret(), "Production"));
    }
}
