using System.ComponentModel.DataAnnotations;

namespace BabelMark;

/// <summary>
/// Settings of the proxy, bound from the <c>BabelMark</c> configuration section.
/// </summary>
public sealed class BabelMarkOptions
{
    public const string SectionName = "BabelMark";

    /// <summary>
    /// Configuration key (also an environment variable) of the passphrase that decrypts the URLs of the registry.
    /// </summary>
    public const string PassphraseKey = "BABELMARK_PASSPHRASE";

    /// <summary>
    /// Passphrase that decrypts the URLs of the registry. Read from <see cref="PassphraseKey"/>.
    /// Without it, the entries of the registry with an encrypted URL are skipped.
    /// </summary>
    public string? Passphrase { get; set; }

    public Uri RegistryUrl { get; set; } = new(MarkdownEntry.RegistryUrl);

    public TimeSpan RegistryRefreshInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Maximum time given to a Markdown server to answer.
    /// </summary>
    public TimeSpan BackendTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Maximum size in bytes of the answer of a Markdown server.
    /// </summary>
    [Range(1024, int.MaxValue)]
    public int MaxBackendResponseSize { get; set; } = 1024 * 1024;

    /// <summary>
    /// The Markdown text sent to the servers is truncated to this number of characters.
    /// </summary>
    [Range(1, 100_000)]
    public int MaxTextLength { get; set; } = 1000;

    /// <summary>
    /// Maximum time of a whole conversion request, all servers included.
    /// </summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(25);

    /// <summary>
    /// Number of conversion requests that a client IP address can make in <see cref="RateLimitWindow"/>.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int RateLimitPermits { get; set; } = 20;

    public TimeSpan RateLimitWindow { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Origins of the web pages allowed to call the API (CORS).
    /// </summary>
    public string[] AllowedOrigins { get; set; } = [];
}
