// Encodes/decodes the URLs of the babelmark-registry (https://github.com/babelmark/babelmark-registry), or a single URL.
using System.Text.Json;
using BabelMark;

if (args.Length is < 2 or > 3 || args[1] is not ("encode" or "decode"))
{
    Console.Error.WriteLine("Usage: EncryptApp <passphrase> encode|decode [url]");
    return 1;
}

var passphrase = args[0];
var encode = args[1] == "encode";

if (args.Length == 3)
{
    Console.WriteLine(encode ? StringCipher.Encrypt(args[2], passphrase) : StringCipher.Decrypt(args[2], passphrase));
    return 0;
}

// Without an URL: print the registry with all its URLs decoded, or all encoded
using var httpClient = new HttpClient();
await using var stream = await httpClient.GetStreamAsync(MarkdownEntry.RegistryUrl);
var entries = await JsonSerializer.DeserializeAsync(stream, MarkdownEntryJsonContext.Default.ListMarkdownEntry) ?? [];
for (var i = 0; i < entries.Count; i++)
{
    var entry = entries[i];
    if (entry.Url.StartsWith("js:", StringComparison.Ordinal))
    {
        continue;
    }

    var url = entry.Url.StartsWith("http", StringComparison.Ordinal) ? entry.Url : StringCipher.Decrypt(entry.Url, passphrase);
    entries[i] = entry with { Url = encode ? StringCipher.Encrypt(url, passphrase) : url };
}

Console.WriteLine(JsonSerializer.Serialize(entries, MarkdownEntryJsonContext.Default.ListMarkdownEntry));
return 0;
