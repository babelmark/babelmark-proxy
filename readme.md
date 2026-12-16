# babelmark-proxy

This is the proxy server that is powering [babelmark3](https://babelmark.github.io)

## Internals

- The server is an ASP.NET Core minimal API on .NET 11.
- The server is responsible for accepting a request on `/api/get?text=XXX` (the text is truncated to 1000 characters) and dispatching the request to all the registered Markdown servers.
- The results are streamed as soon as they are available: one JSON object per Markdown implementation, each followed by an empty line.
- The [babelmark-registry](https://github.com/babelmark/babelmark-registry) is checked every 1 hour to refresh the list if it changed. The URLs of the registry that don't start with `http` are encrypted with a passphrase.
- The server is randomizing the query so that back-end server latency is not ordered.
- The JavaScript implementations of the registry (`js:commonmark.js`, `js:markdown-it`) run in the server with [Jint](https://github.com/sebastienros/jint). Their libraries are the browser bundles of their npm packages, embedded from [src/BabelMark/JavaScript](src/BabelMark/JavaScript) with their license: to update one, replace its file and its version in [JavaScriptRenderer.cs](src/BabelMark/JavaScriptRenderer.cs).
- A Markdown server that doesn't answer within 15 seconds is reported with an error, and each client IP address can make 20 requests per minute (status 429 beyond).
- `/health` is the health check endpoint.

## Configuration

| Setting | Description |
| --- | --- |
| `BABELMARK_PASSPHRASE` | Passphrase that decrypts the URLs of the registry. Without it, the encrypted entries are skipped. For local development: `dotnet user-secrets set BABELMARK_PASSPHRASE <passphrase> --project src/BabelMark` |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | Enables Azure Monitor (Application Insights) with OpenTelemetry. |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | Set to `true` behind a reverse proxy that is not IIS, so that the rate limit sees the IP address of the client. |
| `BabelMark__*` | The other settings of [BabelMarkOptions](src/BabelMark/BabelMarkOptions.cs), such as `BabelMark__AllowedOrigins__0` (CORS) or `BabelMark__RateLimitPermits`. |

## Build

```
cd src
dotnet build
dotnet test
dotnet run --project BabelMark
```

`EncryptApp` encodes or decodes the URLs of the registry: `dotnet run --project EncryptApp -- <passphrase> decode|encode [url]`.

## License

This software is released under the [BSD-Clause 2 license](https://github.com/babelmark/babelmark-proxy/blob/master/license.txt).

## Author

Alexandre MUTEL aka [xoofx](https://xoofx.github.io)
