using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace BabelMark;

/// <summary>
/// Gives the entries of the babelmark-registry with their URL decrypted, refreshed every <see cref="BabelMarkOptions.RegistryRefreshInterval"/>.
/// </summary>
public sealed partial class MarkdownRegistry(
    IHttpClientFactory httpClientFactory,
    IOptions<BabelMarkOptions> options,
    TimeProvider timeProvider,
    ILogger<MarkdownRegistry> logger)
{
    private static readonly TimeSpan RetryDelayAfterFailure = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim refreshLock = new(1, 1);
    private volatile Snapshot? snapshot;

    public async ValueTask<IReadOnlyList<MarkdownEntry>> GetEntriesAsync(CancellationToken cancellationToken)
    {
        var current = snapshot;
        if (current is not null && timeProvider.GetUtcNow() < current.NextRefresh)
        {
            return current.Entries;
        }

        await refreshLock.WaitAsync(cancellationToken);
        try
        {
            // Another request may have refreshed the entries while we were waiting
            current = snapshot;
            var now = timeProvider.GetUtcNow();
            if (current is not null && now < current.NextRefresh)
            {
                return current.Entries;
            }

            try
            {
                var entries = await FetchEntriesAsync(cancellationToken);
                current = new Snapshot(entries, now + options.Value.RegistryRefreshInterval);
                LogRegistryRefreshed(entries.Count);
            }
            catch (Exception exception) when (current is not null && !cancellationToken.IsCancellationRequested)
            {
                // Keep the entries we already have, and retry later
                LogRegistryRefreshFailed(exception);
                current = current with { NextRefresh = now + RetryDelayAfterFailure };
            }

            snapshot = current;
            return current.Entries;
        }
        finally
        {
            refreshLock.Release();
        }
    }

    private async Task<List<MarkdownEntry>> FetchEntriesAsync(CancellationToken cancellationToken)
    {
        var httpClient = httpClientFactory.CreateClient(MarkdownProxy.HttpClientName);
        await using var stream = await httpClient.GetStreamAsync(options.Value.RegistryUrl, cancellationToken);
        var registryEntries = await JsonSerializer.DeserializeAsync(stream, MarkdownEntryJsonContext.Default.ListMarkdownEntry, cancellationToken) ?? [];

        var passphrase = options.Value.Passphrase?.Trim();
        var entries = new List<MarkdownEntry>(registryEntries.Count);
        var skippedCount = 0;
        foreach (var entry in registryEntries)
        {
            if (string.IsNullOrWhiteSpace(entry.Url) || entry.Url.StartsWith("js:", StringComparison.Ordinal))
            {
                entries.Add(entry);
                continue;
            }

            var url = entry.Url;
            if (!url.StartsWith("http", StringComparison.Ordinal))
            {
                if (string.IsNullOrEmpty(passphrase))
                {
                    skippedCount++;
                    continue;
                }

                try
                {
                    url = StringCipher.Decrypt(url, passphrase);
                }
                catch (Exception exception) when (exception is CryptographicException or FormatException)
                {
                    LogInvalidEntry(entry.Name, exception);
                    continue;
                }
            }

            // The text of a GET query is appended to the URL
            if (!url.EndsWith('?') && !url.EndsWith('&'))
            {
                url += "?";
            }

            entries.Add(entry with { Url = url });
        }

        if (skippedCount > 0)
        {
            LogEncryptedEntriesSkipped(skippedCount);
        }

        return entries;
    }

    private sealed record Snapshot(IReadOnlyList<MarkdownEntry> Entries, DateTimeOffset NextRefresh);

    [LoggerMessage(LogLevel.Information, "Registry refreshed with {Count} entries")]
    private partial void LogRegistryRefreshed(int count);

    [LoggerMessage(LogLevel.Warning, "Unable to refresh the registry, keeping the previous entries")]
    private partial void LogRegistryRefreshFailed(Exception exception);

    [LoggerMessage(LogLevel.Warning, "Skipping {Count} entries of the registry: their URL is encrypted and no passphrase is configured (" + BabelMarkOptions.PassphraseKey + ")")]
    private partial void LogEncryptedEntriesSkipped(int count);

    [LoggerMessage(LogLevel.Warning, "Skipping the entry {Name} of the registry: unable to decrypt its URL")]
    private partial void LogInvalidEntry(string name, Exception exception);
}
