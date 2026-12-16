using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Jint;

namespace BabelMark;

/// <summary>
/// The Markdown implementations of the registry that run in JavaScript in the proxy (js:...).
/// </summary>
public sealed class JavaScriptRenderers
{
    private readonly FrozenDictionary<string, JavaScriptRenderer> renderers = new Dictionary<string, JavaScriptRenderer>
    {
        ["js:commonmark.js"] = new(
            "commonmark.js",
            "0.28.1",
            new Uri("https://raw.githubusercontent.com/commonmark/commonmark.js/0.28.1/dist/commonmark.min.js"),
            "var parser = new commonmark.Parser(); var renderer = new commonmark.HtmlRenderer(); function render(text) { return renderer.render(parser.parse(text)); }"),
        ["js:markdown-it"] = new(
            "markdown-it",
            "8.4.0",
            new Uri("https://raw.githubusercontent.com/markdown-it/markdown-it/8.4.0/dist/markdown-it.min.js"),
            "var md = markdownit(); function render(text) { return md.render(text); }"),
    }.ToFrozenDictionary();

    public bool TryGetRenderer(string url, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out JavaScriptRenderer? renderer) => renderers.TryGetValue(url, out renderer);
}

/// <summary>
/// Renders Markdown with a JavaScript library, downloaded at its first use, run in a sandboxed Jint engine.
/// </summary>
public sealed class JavaScriptRenderer(string name, string version, Uri scriptUrl, string setupScript)
{
    // A Jint engine runs one script at a time
    private readonly SemaphoreSlim engineLock = new(1, 1);
    private string? script;
    private Engine? engine;

    public async Task<JsonObject> RenderAsync(HttpClient httpClient, string text, CancellationToken cancellationToken)
    {
        await engineLock.WaitAsync(cancellationToken);
        try
        {
            script ??= await httpClient.GetStringAsync(scriptUrl, cancellationToken);
            engine ??= CreateEngine(script);
            string html;
            try
            {
                html = engine.Invoke("render", text).AsString();
            }
            catch
            {
                // Don't reuse an engine that may have been left in an inconsistent state
                engine = null;
                throw;
            }

            return new JsonObject
            {
                ["name"] = name,
                ["version"] = version,
                ["html"] = html,
            };
        }
        finally
        {
            engineLock.Release();
        }
    }

    private Engine CreateEngine(string libraryScript)
    {
        var newEngine = new Engine(options => options
            .TimeoutInterval(TimeSpan.FromSeconds(5))
            .LimitRecursion(1000)
            .RegexTimeoutInterval(TimeSpan.FromSeconds(1)));
        newEngine.Execute(libraryScript);
        newEngine.Execute(setupScript);
        return newEngine;
    }
}
