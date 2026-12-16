using System.Security.Cryptography;

namespace BabelMark.Tests;

public sealed class StringCipherTests
{
    // Encrypted by the original implementation (Rfc2898DeriveBytes + CryptoStream) that encrypted the registry
    private const string LegacyCipherText = "nn0sN9CM0q+0/aVYJx3PbELTV9SPMRKxJfHrHMICIrlL5JO7A4W6cgMJwpof+CAp0a9a9znpbHh4tzmM1feM4qRsv4bHq2iCXUq6zZyAO/s=";

    [Fact]
    public void Decrypt_ReadsTheFormatOfTheRegistry()
    {
        Assert.Equal("https://example.com/markdown?format=json&", StringCipher.Decrypt(LegacyCipherText, "test-passphrase"));
    }

    [Fact]
    public void Decrypt_GivesBackWhatEncryptGave()
    {
        var cipherText = StringCipher.Encrypt("https://example.com/é", "passphrase");

        Assert.Equal("https://example.com/é", StringCipher.Decrypt(cipherText, "passphrase"));
    }

    [Fact]
    public void Decrypt_FailsWithAnotherPassphrase()
    {
        Assert.Throws<CryptographicException>(() => StringCipher.Decrypt(LegacyCipherText, "wrong-passphrase"));
    }
}
