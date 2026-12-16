using System.Buffers;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.RateLimiting;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using BabelMark;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.Extensions.Options;

const string ConvertPolicy = "convert";

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<BabelMarkOptions>()
    .BindConfiguration(BabelMarkOptions.SectionName)
    .Configure<IConfiguration>((options, configuration) => options.Passphrase ??= configuration[BabelMarkOptions.PassphraseKey])
    .ValidateDataAnnotations()
    .ValidateOnStart();

// Azure Monitor (Application Insights), when its connection string is configured
var applicationInsightsConnectionString = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];
if (!string.IsNullOrWhiteSpace(applicationInsightsConnectionString))
{
    builder.Services.AddOpenTelemetry().UseAzureMonitor(options => options.ConnectionString = applicationInsightsConnectionString);
}

builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<MarkdownRegistry>();
builder.Services.AddSingleton<JavaScriptRenderers>();
builder.Services.AddSingleton<MarkdownProxy>();

builder.Services.AddHttpClient(MarkdownProxy.HttpClientName, (services, client) =>
{
    var options = services.GetRequiredService<IOptions<BabelMarkOptions>>().Value;
    client.Timeout = options.BackendTimeout;
    client.MaxResponseContentBufferSize = options.MaxBackendResponseSize;
    client.DefaultRequestHeaders.UserAgent.ParseAdd("babelmark (+https://github.com/babelmark/babelmark-proxy)");
});

builder.Services.AddOptions<CorsOptions>()
    .Configure<IOptions<BabelMarkOptions>>((cors, options) => cors.AddDefaultPolicy(policy => policy
        .WithOrigins(options.Value.AllowedOrigins)
        .WithMethods(HttpMethods.Get)));
builder.Services.AddCors();

// Each conversion queries all the servers of the registry: limit the conversions per client
builder.Services.AddRateLimiter(rateLimiter =>
{
    rateLimiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    rateLimiter.OnRejected = (context, _) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        return ValueTask.CompletedTask;
    };
    rateLimiter.AddPolicy(ConvertPolicy, context =>
    {
        var options = context.RequestServices.GetRequiredService<IOptions<BabelMarkOptions>>().Value;
        return RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? string.Empty,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = options.RateLimitPermits, Window = options.RateLimitWindow });
    });
});

builder.Services.AddRequestTimeouts();
builder.Services.AddOptions<RequestTimeoutOptions>()
    .Configure<IOptions<BabelMarkOptions>>((timeouts, options) => timeouts.AddPolicy(ConvertPolicy, options.Value.RequestTimeout));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStatusCodePages();
app.UseCors();
app.UseRateLimiter();
app.UseRequestTimeouts();

app.MapGet("/", () => "babelmark-proxy: https://github.com/babelmark/babelmark-proxy");

// Streams the result of each implementation as soon as it is available: one JSON object followed by an empty line.
app.MapGet("/api/get", async (HttpContext context, MarkdownProxy proxy, string? text) =>
{
    var response = context.Response;
    response.ContentType = "application/x-ndjson; charset=utf-8";
    response.Headers.XContentTypeOptions = "nosniff";
    context.Features.GetRequiredFeature<IHttpResponseBodyFeature>().DisableBuffering();

    var writerOptions = new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    await foreach (var result in proxy.ConvertAsync(text ?? string.Empty, context.RequestAborted))
    {
        await using (var writer = new Utf8JsonWriter(response.BodyWriter, writerOptions))
        {
            result.WriteTo(writer);
        }

        response.BodyWriter.Write("\n\n"u8);
        await response.BodyWriter.FlushAsync(context.RequestAborted);
    }
})
.RequireRateLimiting(ConvertPolicy)
.WithRequestTimeout(ConvertPolicy);

app.MapHealthChecks("/health");

app.Run();
