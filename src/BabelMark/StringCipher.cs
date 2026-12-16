using System.Security.Cryptography;
using System.Text;

namespace BabelMark;

/// <summary>
/// Encrypts/decrypts the URLs of the registry with a passphrase.
/// </summary>
/// <remarks>
/// The format is the one of http://stackoverflow.com/a/10177020/1356325, kept as the registry is encrypted with it:
/// base64([16 bytes of salt][16 bytes of IV][AES-128-CBC cipher text]) with the key derived by PBKDF2-SHA1 (1000 iterations).
/// </remarks>
internal static class StringCipher
{
    // Size in bytes of the salt, of the IV and of the key.
    private const int Size = 16;

    private const int DerivationIterations = 1000;

    public static string Encrypt(string plainText, string passPhrase)
    {
        var salt = RandomNumberGenerator.GetBytes(Size);
        var iv = RandomNumberGenerator.GetBytes(Size);
        using var aes = CreateAes(passPhrase, salt);
        var cipherText = aes.EncryptCbc(Encoding.UTF8.GetBytes(plainText), iv);
        return Convert.ToBase64String([.. salt, .. iv, .. cipherText]);
    }

    public static string Decrypt(string cipherText, string passPhrase)
    {
        var bytes = Convert.FromBase64String(cipherText);
        if (bytes.Length <= Size * 2)
        {
            throw new CryptographicException("The cipher text is too short");
        }

        using var aes = CreateAes(passPhrase, bytes.AsSpan(0, Size));
        return Encoding.UTF8.GetString(aes.DecryptCbc(bytes.AsSpan(Size * 2), bytes.AsSpan(Size, Size)));
    }

    private static Aes CreateAes(string passPhrase, ReadOnlySpan<byte> salt)
    {
        var aes = Aes.Create();
        aes.Key = Rfc2898DeriveBytes.Pbkdf2(passPhrase, salt, DerivationIterations, HashAlgorithmName.SHA1, Size);
        return aes;
    }
}
