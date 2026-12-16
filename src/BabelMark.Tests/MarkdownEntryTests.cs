using System.Text.Json;

namespace BabelMark.Tests;

public sealed class MarkdownEntryTests
{
    [Fact]
    public void Deserialize_ReadsTheFormatOfTheRegistry()
    {
        const string Json = """
            [
              { "Name": "a", "Url": "https://a.example", "CommonMark": true, "POST": "true", "VersionHeader": "X-Version" },
              { "name": "b", "url": "js:markdown-it", "commonmark": "false", "post": false }
            ]
            """;

        var entries = JsonSerializer.Deserialize(Json, MarkdownEntryJsonContext.Default.ListMarkdownEntry)!;

        Assert.Equal(new MarkdownEntry { Name = "a", Url = "https://a.example", CommonMark = true, Post = true, VersionHeader = "X-Version" }, entries[0]);
        Assert.Equal(new MarkdownEntry { Name = "b", Url = "js:markdown-it" }, entries[1]);
    }
}
