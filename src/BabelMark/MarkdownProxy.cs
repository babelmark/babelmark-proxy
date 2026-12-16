using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jint;
using Microsoft.Extensions.Options;
using NUglify;
using NUglify.Html;

namespace BabelMark;

/// <summary>
/// Converts a Markdown text with all the implementations of the registry.
/// </summary>
public sealed partial class MarkdownProxy(
    MarkdownRegistry registry,
    JavaScriptRenderers javaScriptRenderers,
    IHttpClientFactory httpClientFactory,
    IOptions<BabelMarkOptions> options,
    TimeProvider timeProvider,
    ILogger<MarkdownProxy> logger)
{
    /// <summary>
    /// Name of the <see cref="HttpClient"/> used to contact the registry and the Markdown servers.
    /// </summary>
    public const string HttpClientName = "babelmark";

    /// <summary>
    /// Gives the result of each implementation as soon as it is available.
    /// </summary>
    public async IAsyncEnumerable<JsonObject> ConvertAsync(string text, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        text = Truncate(text, options.Value.MaxTextLength);

        var entries = (await registry.GetEntriesAsync(cancellationToken)).ToArray();

        // Query the servers in a random order, so that their order doesn't favor some of them
        Random.Shared.Shuffle(entries);

        var httpClient = httpClientFactory.CreateClient(HttpClientName);
        await foreach (var result in Task.WhenEach(entries.Select(entry => ConvertAsync(httpClient, entry, text, cancellationToken))))
        {
            yield return await result;
        }
    }

    private async Task<JsonObject> ConvertAsync(HttpClient httpClient, MarkdownEntry entry, string text, CancellationToken cancellationToken)
    {
        var startTime = timeProvider.GetTimestamp();
        JsonObject result;
        try
        {
            result = await RenderAsync(httpClient, entry, text, cancellationToken);
            AddCleanHtml(result);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            var error = GetErrorMessage(exception);
            if (exception is HttpRequestException or JsonException or TaskCanceledException { InnerException: TimeoutException })
            {
                // A server that is down or slow is common: no need for the stack trace
                LogServerFailed(entry.Name, error);
            }
            else
            {
                LogConversionFailed(entry.Name, exception);
            }

            // In case of an error, we still return an object
            result = new JsonObject
            {
                ["version"] = "unknown",
                ["error"] = error,
            };
        }

        // Use the name from the registry, not the one returned
        result["name"] = entry.Name;
        result["repo"] = entry.Repo;
        result["cmark"] = entry.CommonMark;
        result["lang"] = entry.Lang;
        result["time"] = timeProvider.GetElapsedTime(startTime).TotalSeconds;
        return result;
    }

    private async Task<JsonObject> RenderAsync(HttpClient httpClient, MarkdownEntry entry, string text, CancellationToken cancellationToken)
    {
        if (javaScriptRenderers.TryGetRenderer(entry.Url, out var renderer))
        {
            return await renderer.RenderAsync(text, cancellationToken);
        }

        if (entry.Post)
        {
            using var content = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
            content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
            using var response = await httpClient.PostAsync(entry.Url, content, cancellationToken);
            response.EnsureSuccessStatusCode();
            var result = new JsonObject
            {
                ["html"] = await response.Content.ReadAsStringAsync(cancellationToken),
            };

            if (!string.IsNullOrWhiteSpace(entry.VersionHeader) && response.Headers.TryGetValues(entry.VersionHeader, out var versions))
            {
                result["version"] = versions.FirstOrDefault();
            }

            return result;
        }

        var json = await httpClient.GetStringAsync(entry.Url + "text=" + Uri.EscapeDataString(text), cancellationToken);
        return JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("The server returned no JSON object");
    }

    /// <summary>
    /// Adds a normalized HTML (html_clean) to compare the implementations, and the same without JavaScript (html_safe).
    /// </summary>
    private static void AddCleanHtml(JsonObject result)
    {
        var html = result["html"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        if (string.IsNullOrWhiteSpace(html))
        {
            result["html_clean"] = string.Empty;
            result["html_safe"] = string.Empty;
            return;
        }

        var settings = HtmlSettings.Pretty();
        settings.IsFragmentOnly = true;
        settings.MinifyCss = false;
        settings.MinifyCssAttributes = false;
        settings.MinifyJs = false;
        result["html_clean"] = Uglify.Html(html, settings).Code;

        settings.RemoveJavaScript = true;
        result["html_safe"] = Uglify.Html(html, settings).Code;
    }

    /// <summary>
    /// Gives a message that can be shown to anyone: it must not reveal the URL of a server, as the registry keeps it secret.
    /// </summary>
    private static string GetErrorMessage(Exception exception) => exception switch
    {
        TaskCanceledException { InnerException: TimeoutException } => "The server did not answer in time",
        TimeoutException => "The conversion did not end in time",
        HttpRequestException { StatusCode: { } statusCode } => $"The server answered with the HTTP status {(int)statusCode} ({statusCode})",
        HttpRequestException httpRequestException => $"Unable to contact the server ({httpRequestException.HttpRequestError})",
        JsonException => "The server answered with invalid JSON",
        InvalidDataException or JintException => exception.Message,
        _ => "Unexpected error",
    };

    private static string Truncate(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        // Don't cut a surrogate pair
        return text[..(char.IsHighSurrogate(text[maxLength - 1]) ? maxLength - 1 : maxLength)];
    }

    [LoggerMessage(LogLevel.Warning, "Conversion with {Name} failed: {Error}")]
    private partial void LogServerFailed(string name, string error);

    [LoggerMessage(LogLevel.Warning, "Conversion with {Name} failed")]
    private partial void LogConversionFailed(string name, Exception exception);
}
