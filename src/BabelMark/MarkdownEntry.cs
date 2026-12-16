using System.Text.Json;
using System.Text.Json.Serialization;

namespace BabelMark;

/// <summary>
/// A Markdown implementation of the babelmark-registry (https://github.com/babelmark/babelmark-registry).
/// </summary>
public sealed record MarkdownEntry
{
    public const string RegistryUrl = "https://raw.githubusercontent.com/babelmark/babelmark-registry/master/registry.json";

    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// URL of the server: plain (http...), encrypted with <see cref="StringCipher"/>, or a JavaScript implementation (js:...).
    /// </summary>
    public string Url { get; init; } = string.Empty;

    public string? Lang { get; init; }

    public string? Repo { get; init; }

    [JsonConverter(typeof(LenientBooleanConverter))]
    public bool CommonMark { get; init; }

    /// <summary>
    /// The server takes the Markdown text as the body of a POST and answers with the HTML, instead of answering a GET with JSON.
    /// </summary>
    [JsonPropertyName("POST")]
    [JsonConverter(typeof(LenientBooleanConverter))]
    public bool Post { get; init; }

    /// <summary>
    /// For a <see cref="Post"/> server, the response header that gives its version.
    /// </summary>
    public string? VersionHeader { get; init; }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(List<MarkdownEntry>))]
internal sealed partial class MarkdownEntryJsonContext : JsonSerializerContext;

/// <summary>
/// Reads a boolean also written as a string, as the registry has <c>"POST": "true"</c>.
/// </summary>
internal sealed class LenientBooleanConverter : JsonConverter<bool>
{
    public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.True => true,
        JsonTokenType.False => false,
        JsonTokenType.String when bool.TryParse(reader.GetString(), out var value) => value,
        _ => throw new JsonException($"Expecting a boolean instead of {reader.TokenType}"),
    };

    public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options) => writer.WriteBooleanValue(value);
}
