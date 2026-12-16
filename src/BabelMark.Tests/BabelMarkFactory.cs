using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace BabelMark.Tests;

/// <summary>
/// Runs the proxy in memory, with <see cref="Backends"/> in place of the network.
/// </summary>
public sealed class BabelMarkFactory : WebApplicationFactory<Program>
{
    public const string Passphrase = "test-passphrase";

    private readonly Dictionary<string, string?> settings = new()
    {
        [BabelMarkOptions.PassphraseKey] = Passphrase,
    };

    public FakeHttpMessageHandler Backends { get; } = new();

    public FakeTimeProvider TimeProvider { get; } = new();

    public BabelMarkFactory WithSetting(string key, string? value)
    {
        settings[key] = value;
        return this;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(settings));
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(TimeProvider);
            services.AddHttpClient(MarkdownProxy.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Backends);
        });
    }
}
