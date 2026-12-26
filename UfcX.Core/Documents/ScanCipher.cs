using System.Security.Cryptography;
using System.Text;

namespace UfcX.Core.Documents;

/// <summary>
/// Encrypts scans before they are written to the disk (AES-256-GCM). Someone who gets the disk, a backup or the folder
/// sees only noise; the key is not stored next to the files. GCM also notices when a file was changed or when one
/// member's file was put in the place of another's, because the storage key is part of what is checked.
/// File: "UFX1" | 12 bytes nonce | 16 bytes tag | the encrypted scan.
/// </summary>
public sealed class ScanCipher
{
    public const int KeyBytes = 32;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private static readonly byte[] Magic = "UFX1"u8.ToArray();
    private static readonly int HeaderBytes = Magic.Length + NonceBytes + TagBytes;

    private readonly byte[] _key;

    private ScanCipher(byte[] key) => _key = key;

    /// <summary>Reads the key from the configuration: 32 random bytes in base64 (openssl rand -base64 32).</summary>
    public static ScanCipher FromBase64(string text)
    {
        var key = new byte[KeyBytes];
        if (!Convert.TryFromBase64String(text.Trim(), key, out var written) || written != KeyBytes)
            throw new InvalidOperationException($"Storage:EncryptionKey must be exactly {KeyBytes} bytes in base64 (openssl rand -base64 32).");
        return new ScanCipher(key);
    }

    public static bool IsEncrypted(ReadOnlySpan<byte> file) => file.Length >= HeaderBytes && file[..Magic.Length].SequenceEqual(Magic);

    public byte[] Encrypt(ReadOnlySpan<byte> content, string storageKey)
    {
        var file = new byte[HeaderBytes + content.Length];
        Magic.CopyTo(file, 0);
        var nonce = file.AsSpan(Magic.Length, NonceBytes);
        RandomNumberGenerator.Fill(nonce);   // never the same nonce twice with one key

        using var aes = new AesGcm(_key, TagBytes);
        aes.Encrypt(nonce, content, file.AsSpan(HeaderBytes), file.AsSpan(Magic.Length + NonceBytes, TagBytes), Encoding.UTF8.GetBytes(storageKey));
        return file;
    }

    /// <summary>Throws CryptographicException when the key is wrong or the file was changed.</summary>
    public byte[] Decrypt(ReadOnlySpan<byte> file, string storageKey)
    {
        if (!IsEncrypted(file)) throw new CryptographicException("Not an encrypted scan.");
        var content = new byte[file.Length - HeaderBytes];
        using var aes = new AesGcm(_key, TagBytes);
        aes.Decrypt(file.Slice(Magic.Length, NonceBytes), file[HeaderBytes..], file.Slice(Magic.Length + NonceBytes, TagBytes), content, Encoding.UTF8.GetBytes(storageKey));
        return content;
    }
}
