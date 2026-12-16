using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace BabelMark.Tests;

/// <summary>
/// Plays the registry and the Markdown servers: answers the requests by their URL without its query.
/// </summary>
public sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, Func<HttpRequestMessage, string?, HttpResponseMessage>> routes = new();

    public ConcurrentQueue<RecordedRequest> Requests { get; } = new();

    public void Map(string url, Func<HttpRequestMessage, string?, HttpResponseMessage> respond) => routes[url] = respond;

    public void Map(string url, string content, string mediaType = "application/json", HttpStatusCode statusCode = HttpStatusCode.OK)
        => Map(url, (_, _) => new HttpResponseMessage(statusCode) { Content = new StringContent(content, Encoding.UTF8, mediaType) });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue(new RecordedRequest(request.Method, request.RequestUri!, body));
        return routes.TryGetValue(request.RequestUri!.GetLeftPart(UriPartial.Path), out var respond)
            ? respond(request, body)
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}

public sealed record RecordedRequest(HttpMethod Method, Uri Uri, string? Body);
