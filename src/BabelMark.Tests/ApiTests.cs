using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BabelMark.Tests;

public sealed class ApiTests : IDisposable
{
    private readonly BabelMarkFactory factory = new();

    public void Dispose() => factory.Dispose();

    [Fact]
    public async Task Get_StreamsTheResultOfEachImplementation()
    {
        SetRegistry(
            new { Name = "encrypted", Url = StringCipher.Encrypt("https://secret.example/md", BabelMarkFactory.Passphrase), Lang = "C", Repo = "https://repo.example", CommonMark = true },
            new { Name = "plain", Url = "https://plain.example/md?format=json&" },
            new { Name = "post", Url = "https://post.example/md", POST = "true", VersionHeader = "X-Version" });
        factory.Backends.Map("https://secret.example/md", """{"name":"ignored","version":"1.2","html":"<p>hello</p>"}""");
        factory.Backends.Map("https://plain.example/md", """{"html":""}""");
        factory.Backends.Map("https://post.example/md", (_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<p>posted</p>") };
            response.Headers.Add("X-Version", "3.4");
            return response;
        });

        var response = await factory.CreateClient().GetAsync("/api/get?text=hello", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/x-ndjson", response.Content.Headers.ContentType?.MediaType);
        var results = await ReadResultsAsync(response);
        Assert.Equal(["encrypted", "plain", "post"], results.Keys.Order());

        var encrypted = results["encrypted"];
        Assert.Equal("1.2", (string?)encrypted["version"]);
        Assert.Equal("<p>hello</p>", (string?)encrypted["html"]);
        Assert.Contains("hello", (string?)encrypted["html_clean"]);
        Assert.Contains("hello", (string?)encrypted["html_safe"]);
        Assert.Equal("C", (string?)encrypted["lang"]);
        Assert.Equal("https://repo.example", (string?)encrypted["repo"]);
        Assert.True((bool?)encrypted["cmark"]);
        Assert.True((double?)encrypted["time"] >= 0);

        Assert.Equal(string.Empty, (string?)results["plain"]["html_clean"]);
        Assert.Equal("3.4", (string?)results["post"]["version"]);
        Assert.Equal("<p>posted</p>", (string?)results["post"]["html"]);

        var requests = factory.Backends.Requests.Where(request => request.Uri.AbsoluteUri != MarkdownEntry.RegistryUrl).ToList();
        Assert.Contains(requests, request => request.Uri.AbsoluteUri == "https://secret.example/md?text=hello");
        Assert.Contains(requests, request => request.Uri.AbsoluteUri == "https://plain.example/md?format=json&text=hello");
        Assert.Contains(requests, request => request.Method == HttpMethod.Post && request.Uri.AbsoluteUri == "https://post.example/md?" && request.Body == "hello");
    }

    [Fact]
    public async Task Get_ReportsTheErrorsOfTheServersWithoutTheirUrl()
    {
        SetRegistry(
            new { Name = "failing", Url = StringCipher.Encrypt("https://failing.secret.example/md", BabelMarkFactory.Passphrase) },
            new { Name = "unreachable", Url = StringCipher.Encrypt("https://unreachable.secret.example/md", BabelMarkFactory.Passphrase) },
            new { Name = "invalid", Url = "https://invalid.example/md" });
        factory.Backends.Map("https://failing.secret.example/md", "oops", "text/plain", HttpStatusCode.InternalServerError);
        factory.Backends.Map("https://unreachable.secret.example/md", (_, _) =>
            throw new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known. (unreachable.secret.example:443)"));
        factory.Backends.Map("https://invalid.example/md", "<html>", "text/html");

        var results = await ReadResultsAsync(await factory.CreateClient().GetAsync("/api/get?text=a", TestContext.Current.CancellationToken));

        Assert.Equal("The server answered with the HTTP status 500 (InternalServerError)", (string?)results["failing"]["error"]);
        Assert.Equal("Unable to contact the server (NameResolutionError)", (string?)results["unreachable"]["error"]);
        Assert.Equal("The server answered with invalid JSON", (string?)results["invalid"]["error"]);
        Assert.All(results.Values, result => Assert.Equal("unknown", (string?)result["version"]));
    }

    [Fact]
    public async Task Get_TruncatesTheText()
    {
        factory.WithSetting("BabelMark:MaxTextLength", "5");
        SetRegistry(new { Name = "plain", Url = "https://plain.example/md" });
        factory.Backends.Map("https://plain.example/md", """{"html":"<p>x</p>"}""");

        await factory.CreateClient().GetStringAsync("/api/get?text=abcdefgh", TestContext.Current.CancellationToken);

        Assert.Contains(factory.Backends.Requests, request => request.Uri.AbsoluteUri == "https://plain.example/md?text=abcde");
    }

    [Fact]
    public async Task Get_RunsTheJavaScriptImplementations()
    {
        SetRegistry(new { Name = "commonmark.js", Url = "js:commonmark.js", CommonMark = true });
        factory.Backends.Map(
            "https://raw.githubusercontent.com/commonmark/commonmark.js/0.28.1/dist/commonmark.min.js",
            """
            var commonmark = {
                Parser: function () { this.parse = function (text) { return text; }; },
                HtmlRenderer: function () { this.render = function (document) { return "<p>" + document + "</p>"; }; }
            };
            """,
            "text/javascript");

        var results = await ReadResultsAsync(await factory.CreateClient().GetAsync("/api/get?text=hi", TestContext.Current.CancellationToken));

        var result = Assert.Single(results.Values);
        Assert.Equal("<p>hi</p>", (string?)result["html"]);
        Assert.Equal("0.28.1", (string?)result["version"]);
        Assert.Equal("commonmark.js", (string?)result["name"]);
    }

    [Fact]
    public async Task Get_SkipsTheEncryptedEntriesWithoutPassphrase()
    {
        factory.WithSetting(BabelMarkOptions.PassphraseKey, null);
        SetRegistry(
            new { Name = "encrypted", Url = StringCipher.Encrypt("https://secret.example/md", BabelMarkFactory.Passphrase) },
            new { Name = "plain", Url = "https://plain.example/md" });
        factory.Backends.Map("https://plain.example/md", """{"html":"<p>x</p>"}""");

        var results = await ReadResultsAsync(await factory.CreateClient().GetAsync("/api/get?text=a", TestContext.Current.CancellationToken));

        Assert.Equal("plain", Assert.Single(results.Keys));
    }

    [Fact]
    public async Task Get_KeepsTheRegistryWhenItsRefreshFails()
    {
        SetRegistry(new { Name = "plain", Url = "https://plain.example/md" });
        factory.Backends.Map("https://plain.example/md", """{"html":"<p>x</p>"}""");
        var client = factory.CreateClient();
        await client.GetStringAsync("/api/get?text=a", TestContext.Current.CancellationToken);

        factory.Backends.Map(MarkdownEntry.RegistryUrl, "unavailable", "text/plain", HttpStatusCode.ServiceUnavailable);
        factory.TimeProvider.Advance(TimeSpan.FromHours(2));
        var results = await ReadResultsAsync(await client.GetAsync("/api/get?text=a", TestContext.Current.CancellationToken));

        Assert.Equal("plain", Assert.Single(results.Keys));
        Assert.Equal(2, factory.Backends.Requests.Count(request => request.Uri.AbsoluteUri == MarkdownEntry.RegistryUrl));
    }

    [Fact]
    public async Task Get_LimitsTheRequestsOfAClient()
    {
        factory.WithSetting("BabelMark:RateLimitPermits", "1");
        SetRegistry();
        var client = factory.CreateClient();

        var first = await client.GetAsync("/api/get?text=a", TestContext.Current.CancellationToken);
        var second = await client.GetAsync("/api/get?text=a", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.NotNull(second.Headers.RetryAfter);
    }

    [Theory]
    [InlineData("https://babelmark.github.io", true)]
    [InlineData("https://johnmacfarlane.net", true)]
    [InlineData("https://example.com", false)]
    public async Task Get_AllowsOnlyTheKnownOrigins(string origin, bool allowed)
    {
        SetRegistry();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/get?text=a");
        request.Headers.Add("Origin", origin);

        var response = await factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(allowed, response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values) && values.Single() == origin);
    }

    [Fact]
    public async Task Health_IsHealthy()
    {
        var response = await factory.CreateClient().GetStringAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal("Healthy", response);
    }

    private void SetRegistry(params object[] entries) => factory.Backends.Map(MarkdownEntry.RegistryUrl, JsonSerializer.Serialize(entries));

    private static async Task<Dictionary<string, JsonObject>> ReadResultsAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.EndsWith("\n\n", body);
        return body.Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(json => JsonNode.Parse(json)!.AsObject())
            .ToDictionary(result => (string)result["name"]!);
    }
}
