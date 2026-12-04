using System.Net;
using System.Net.Http.Headers;

using FellowshipAnalyzer.Api.Core.Caching;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace FellowshipAnalyzer.Api.Server.Tests;

/// <summary>
/// The <c>FellowshipAnalyzer.Api.Server</c> host from its own <c>Program</c>, on Kestrel at a free loopback port,
/// in the Production environment. The persistent cache is <see cref="NonSeekablePersistentCache"/> and both upstream
/// <see cref="HttpClient"/>s end at <see cref="FakeUpstream"/>; the resilience and service discovery handlers stay in place.
/// </summary>
public sealed class ApiServerHost : IAsyncLifetime
{
    public const string AllowedOrigin = "https://app.fellowshipanalyzer.test";
    private const string UpstreamBase = "https://upstream.fellowshiplogs.test";

    private readonly Factory _factory;

    public ApiServerHost()
    {
        _factory = new Factory(Upstream, Cache);
    }

    public FakeUpstream Upstream { get; } = new();

    public NonSeekablePersistentCache Cache { get; } = new();

    /// <summary>Base address of the Kestrel listener, ending in a slash.</summary>
    public Uri Address { get; private set; } = null!;

    /// <summary>Client over <see cref="SocketsHttpHandler"/> with decompression off, so headers and body are the bytes on the wire.</summary>
    public HttpClient Client { get; private set; } = null!;

    public Task InitializeAsync()
    {
        _factory.UseKestrel(0);
        _factory.StartServer();

        var listening = _factory.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.First();
        var uri = new Uri(listening.Replace("[::]", "127.0.0.1").Replace("0.0.0.0", "127.0.0.1").Replace("://+", "://127.0.0.1").Replace("://*", "://127.0.0.1"));
        Address = new Uri($"{uri.Scheme}://{uri.Authority}/");

        Client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None, UseProxy = false })
        {
            BaseAddress = Address,
            Timeout = TimeSpan.FromSeconds(30),
        };
        Client.DefaultRequestHeaders.AcceptEncoding.Clear();
        Client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        await _factory.DisposeAsync();
    }

    private sealed class Factory(FakeUpstream upstream, NonSeekablePersistentCache cache) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("S3Cache:Bucket", "fellowshipanalyzer-server-tests");
            builder.UseSetting("FellowshipLogs:ClientId", "server-tests");
            builder.UseSetting("FellowshipLogs:ClientSecret", "server-tests");
            builder.UseSetting("FellowshipLogs:TokenEndpoint", UpstreamBase + FakeUpstream.TokenPath);
            builder.UseSetting("FellowshipLogs:GraphQlEndpoint", UpstreamBase + "/api/v2/client");
            builder.UseSetting("Cors:AllowedOrigins:0", AllowedOrigin);
            builder.UseSetting("CloudWatchLogs:LogGroup", "");
            builder.UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", "");

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IPersistentCache>();
                services.AddSingleton<IPersistentCache>(cache);
                services.AddHttpClient("FellowshipLogsAuth").ConfigurePrimaryHttpMessageHandler(upstream.CreateHandler);
                services.AddHttpClient("FellowshipLogsApiClient").ConfigurePrimaryHttpMessageHandler(upstream.CreateHandler);
            });
        }
    }
}
