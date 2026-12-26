using System.Security.Cryptography;
using System.Text;
using UfcX.Core.Documents;

namespace UfcX.Tests;

public class ScanCipherTests
{
    private static ScanCipher NewCipher() => ScanCipher.FromBase64(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    private static readonly byte[] Scan = Encoding.UTF8.GetBytes("%PDF-1.7 medical exam of Ana Horvat");

    private static bool Refuses(Action open)
    {
        try { open(); return false; }
        catch (CryptographicException) { return true; }
    }

    [Fact]
    public void What_was_encrypted_comes_back_the_same()
    {
        var cipher = NewCipher();
        Assert.True(cipher.Decrypt(cipher.Encrypt(Scan, "1/2/a"), "1/2/a").SequenceEqual(Scan));
        Assert.Equal(0, cipher.Decrypt(cipher.Encrypt([], "1/2/a"), "1/2/a").Length);
    }

    [Fact]
    public void The_file_shows_nothing_and_is_different_every_time()
    {
        var cipher = NewCipher();
        var first = cipher.Encrypt(Scan, "1/2/a");

        Assert.True(ScanCipher.IsEncrypted(first));
        Assert.False(ScanCipher.IsEncrypted(Scan));
        Assert.False(Encoding.Latin1.GetString(first).Contains("Horvat"));
        Assert.False(first.SequenceEqual(cipher.Encrypt(Scan, "1/2/a")));
    }

    [Fact]
    public void A_wrong_key_a_changed_byte_or_a_file_from_another_member_is_refused()
    {
        var cipher = NewCipher();
        var file = cipher.Encrypt(Scan, "1/2/a");
        var changed = (byte[])file.Clone();
        changed[^1] ^= 1;

        Assert.True(Refuses(() => NewCipher().Decrypt(file, "1/2/a")));
        Assert.True(Refuses(() => cipher.Decrypt(changed, "1/2/a")));
        Assert.True(Refuses(() => cipher.Decrypt(file, "1/3/a")));
        Assert.True(Refuses(() => cipher.Decrypt(Scan, "1/2/a")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("c2hvcnQ=")]
    public async Task A_key_that_is_not_32_bytes_is_refused(string key) =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => { ScanCipher.FromBase64(key); return Task.CompletedTask; });
}
