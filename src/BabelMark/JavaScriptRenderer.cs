using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using Jint;

namespace BabelMark;

/// <summary>
/// The Markdown implementations of the registry that run in JavaScript in the proxy (js:...).
/// </summary>
/// <remarks>
/// Their libraries are the browser bundles of their npm packages, embedded from the JavaScript folder with their license.
/// </remarks>
public sealed class JavaScriptRenderers
{
    private readonly FrozenDictionary<string, JavaScriptRenderer> renderers = new Dictionary<string, JavaScriptRenderer>
    {
        ["js:commonmark.js"] = new(
            "commonmark.js",
            "0.31.2",
            "commonmark.min.js",
            "var parser = new commonmark.Parser(); var renderer = new commonmark.HtmlRenderer(); function render(text) { return renderer.render(parser.parse(text)); }"),
        ["js:markdown-it"] = new(
            "markdown-it",
            "15.1.0",
            "markdown-it.min.js",
            "var md = markdownit(); function render(text) { return md.render(text); }"),
    }.ToFrozenDictionary();

    public bool TryGetRenderer(string url, [NotNullWhen(true)] out JavaScriptRenderer? renderer) => renderers.TryGetValue(url, out renderer);
}

/// <summary>
/// Renders Markdown with an embedded JavaScript library, run in a sandboxed Jint engine.
/// </summary>
public sealed class JavaScriptRenderer(string name, string version, string libraryResourceName, string setupScript)
{
    // A Jint engine runs one script at a time
    private readonly SemaphoreSlim engineLock = new(1, 1);
    private Engine? engine;

    public async Task<JsonObject> RenderAsync(string text, CancellationToken cancellationToken)
    {
        await engineLock.WaitAsync(cancellationToken);
        try
        {
            // The engine runs synchronously: let the caller query the other servers meanwhile
            var html = await Task.Run(() => Render(text), cancellationToken);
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

    private string Render(string text)
    {
        engine ??= CreateEngine();
        try
        {
            return engine.Invoke("render", text).AsString();
        }
        catch
        {
            // Don't reuse an engine that may have been left in an inconsistent state
            engine = null;
            throw;
        }
    }

    private Engine CreateEngine()
    {
        using var stream = typeof(JavaScriptRenderer).Assembly.GetManifestResourceStream(libraryResourceName)
            ?? throw new InvalidOperationException($"The JavaScript library {libraryResourceName} is not embedded");
        using var reader = new StreamReader(stream);
        var newEngine = new Engine(options => options
            .TimeoutInterval(TimeSpan.FromSeconds(5))
            .LimitRecursion(1000)
            .RegexTimeoutInterval(TimeSpan.FromSeconds(1)));
        newEngine.Execute(reader.ReadToEnd());
        newEngine.Execute(setupScript);
        return newEngine;
    }
}
