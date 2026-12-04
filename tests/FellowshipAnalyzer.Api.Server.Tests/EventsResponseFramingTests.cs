using System.Net;
using System.Net.Sockets;
using System.Text;

using Shouldly;

using Xunit;
using Xunit.Abstractions;

namespace FellowshipAnalyzer.Api.Server.Tests;

/// <summary>
/// Framing of the events and deaths responses on real Kestrel sockets: every path sends a
/// <c>Content-Length</c> header and no chunked transfer encoding.
/// </summary>
public sealed class EventsResponseFramingTests(ApiServerHost host, ITestOutputHelper output) : IClassFixture<ApiServerHost>
{
    public enum Endpoint
    {
        Events,
        Deaths,
    }

    [Theory]
    [InlineData(Endpoint.Events)]
    [InlineData(Endpoint.Deaths)]
    public async Task Path1_MissAcceptingGzip_SendsGzipBodyWithContentLength(Endpoint endpoint)
    {
        var path = $"Path 1 (cache miss, accepts gzip) on {endpoint}";
        var reference = await GetAsync(Url(endpoint, $"p1-ref-{endpoint}"), acceptEncoding: null, "reference identity miss");
        reference.Status.ShouldBe(HttpStatusCode.OK);

        var response = await GetAsync(Url(endpoint, $"p1-{endpoint}"), "gzip", path);

        response.Status.ShouldBe(HttpStatusCode.OK, path);
        ShouldHaveContentLengthAndNoChunking(response, path);
        response.CacheStatus.ShouldBe("MISS", path);
        response.ContentEncoding.ShouldBe("gzip", path);
        response.VaryIncludes("Accept-Encoding").ShouldBeTrue($"{path}: Vary is [{string.Join(", ", response.Vary)}].");
        response.Gunzipped().ShouldBe(reference.Body, path);
        WireResponse.EventsOf(reference.Body).ShouldBe(Expected(endpoint), path);
    }

    [Theory]
    [InlineData(Endpoint.Events, null)]
    [InlineData(Endpoint.Events, "br")]
    [InlineData(Endpoint.Deaths, null)]
    [InlineData(Endpoint.Deaths, "br")]
    public async Task Path2_MissNotAcceptingGzip_SendsJsonBodyWithContentLength(Endpoint endpoint, string? acceptEncoding)
    {
        var path = $"Path 2 (cache miss, Accept-Encoding {acceptEncoding ?? "absent"}) on {endpoint}";

        var response = await GetAsync(Url(endpoint, $"p2-{acceptEncoding ?? "none"}-{endpoint}"), acceptEncoding, path);

        response.Status.ShouldBe(HttpStatusCode.OK, path);
        ShouldHaveContentLengthAndNoChunking(response, path);
        response.CacheStatus.ShouldBe("MISS", path);
        response.ContentEncoding.ShouldBeNull(path);
        response.VaryIncludes("Accept-Encoding").ShouldBeTrue($"{path}: Vary is [{string.Join(", ", response.Vary)}].");
        WireResponse.EventsOf(response.Body).ShouldBe(Expected(endpoint), path);
    }

    [Theory]
    [InlineData(Endpoint.Events)]
    [InlineData(Endpoint.Deaths)]
    public async Task Path3_HitOnStoredGzipAcceptingGzip_SendsStoredGzipBodyWithContentLength(Endpoint endpoint)
    {
        var path = $"Path 3 (cache hit on stored gzip, accepts gzip) on {endpoint}";
        var reference = await GetAsync(Url(endpoint, $"p3-ref-{endpoint}"), acceptEncoding: null, "reference identity miss");
        reference.Status.ShouldBe(HttpStatusCode.OK);
        var url = Url(endpoint, $"p3-{endpoint}");

        var miss = await GetAsync(url, "gzip", "priming miss");
        var hit = await GetAsync(url, "gzip", path);

        miss.CacheStatus.ShouldBe("MISS");
        hit.Status.ShouldBe(HttpStatusCode.OK, path);
        ShouldHaveContentLengthAndNoChunking(hit, path);
        hit.CacheStatus.ShouldBe("HIT", path);
        hit.ContentEncoding.ShouldBe("gzip", path);
        hit.VaryIncludes("Accept-Encoding").ShouldBeTrue($"{path}: Vary is [{string.Join(", ", hit.Vary)}].");
        hit.Gunzipped().ShouldBe(reference.Body, path);
        WireResponse.EventsOf(reference.Body).ShouldBe(Expected(endpoint), path);
    }

    [Theory]
    [InlineData(Endpoint.Events)]
    [InlineData(Endpoint.Deaths)]
    public async Task Path4_HitOnStoredGzipNotAcceptingGzip_SendsJsonBodyWithContentLength(Endpoint endpoint)
    {
        var path = $"Path 4 (cache hit on stored gzip, Accept-Encoding absent) on {endpoint}";
        var url = Url(endpoint, $"p4-{endpoint}");

        var miss = await GetAsync(url, acceptEncoding: null, "priming miss");
        var hit = await GetAsync(url, acceptEncoding: null, path);

        miss.CacheStatus.ShouldBe("MISS");
        hit.Status.ShouldBe(HttpStatusCode.OK, path);
        ShouldHaveContentLengthAndNoChunking(hit, path);
        hit.CacheStatus.ShouldBe("HIT", path);
        hit.ContentEncoding.ShouldBeNull(path);
        hit.VaryIncludes("Accept-Encoding").ShouldBeTrue($"{path}: Vary is [{string.Join(", ", hit.Vary)}].");
        hit.Body.ShouldBe(miss.Body, path);
        WireResponse.EventsOf(hit.Body).ShouldBe(Expected(endpoint), path);
    }

    [Theory]
    [InlineData(Endpoint.Events)]
    [InlineData(Endpoint.Deaths)]
    public async Task Path5_InProgressDungeon_SendsJsonBodyWithContentLength(Endpoint endpoint)
    {
        var path = $"Path 5 (in-progress dungeon, no-store) on {endpoint}";

        var response = await GetAsync(Url(endpoint, $"{FakeUpstream.InProgressPrefix}p5-{endpoint}"), "gzip", path);

        response.Status.ShouldBe(HttpStatusCode.OK, path);
        ShouldHaveContentLengthAndNoChunking(response, path);
        response.CacheControl.ShouldBe("no-store", path);
        response.ContentEncoding.ShouldBeNull(path);
        WireResponse.InProgressOf(response.Body).ShouldBeTrue(path);
        WireResponse.EventsOf(response.Body).ShouldBe(Expected(endpoint), path);
    }

    [Theory]
    [InlineData(Endpoint.Events)]
    [InlineData(Endpoint.Deaths)]
    public async Task AllowedOriginAcceptingGzip_ReceivesAllowOriginAndVaryOnOriginAndAcceptEncoding_OnMissAndOnHit(Endpoint endpoint)
    {
        var url = Url(endpoint, $"cors-{endpoint}");

        var miss = await GetAsync(url, "gzip", $"CORS miss on {endpoint}", ApiServerHost.AllowedOrigin);
        var hit = await GetAsync(url, "gzip", $"CORS hit on {endpoint}", ApiServerHost.AllowedOrigin);

        foreach (var (response, label, cacheStatus) in new[] { (miss, "miss", "MISS"), (hit, "hit", "HIT") })
        {
            var path = $"CORS {label} on {endpoint}";
            response.Status.ShouldBe(HttpStatusCode.OK, path);
            response.CacheStatus.ShouldBe(cacheStatus, path);
            response.AccessControlAllowOrigin.ShouldBe(ApiServerHost.AllowedOrigin, path);
            response.VaryIncludes("Origin").ShouldBeTrue($"{path}: Vary is [{string.Join(", ", response.Vary)}].");
            response.VaryIncludes("Accept-Encoding").ShouldBeTrue($"{path}: Vary is [{string.Join(", ", response.Vary)}].");
        }
    }

    [Theory]
    [InlineData(Endpoint.Events)]
    [InlineData(Endpoint.Deaths)]
    public async Task Path3_RawSocket_HitAcceptingGzip_HeadHasContentLengthAndNoTransferEncoding(Endpoint endpoint)
    {
        var url = Url(endpoint, $"raw-{endpoint}");
        var miss = await GetAsync(url, "gzip", "priming miss");
        miss.CacheStatus.ShouldBe("MISS");

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host.Address.Host, host.Address.Port);
        await using var stream = tcp.GetStream();
        var request = $"GET /{url} HTTP/1.1\r\nHost: {host.Address.Authority}\r\nAccept-Encoding: gzip\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));

        using var received = new MemoryStream();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await stream.CopyToAsync(received, timeout.Token);
        var raw = received.ToArray();
        var headEnd = raw.AsSpan().IndexOf("\r\n\r\n"u8);
        headEnd.ShouldBeGreaterThan(0, "The response has no end of head.");
        var lines = Encoding.ASCII.GetString(raw, 0, headEnd).Split("\r\n");
        output.WriteLine($"Raw socket hit on {endpoint}:{Environment.NewLine}{string.Join(Environment.NewLine, lines)}");

        var path = $"Path 3 raw socket (cache hit on stored gzip, accepts gzip) on {endpoint}";
        lines[0].ShouldStartWith("HTTP/1.1 200", customMessage: path);
        lines.ShouldContain(line => line.StartsWith("X-FellowshipAnalyzer-Cache: HIT", StringComparison.OrdinalIgnoreCase), path);
        lines.ShouldContain(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase), $"{path}: the response head has no Content-Length line.");
        lines.ShouldNotContain(line => line.StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase), $"{path}: the response head has a Transfer-Encoding line.");
    }

    private static void ShouldHaveContentLengthAndNoChunking(WireResponse response, string path)
    {
        response.ContentLengthHeader.ShouldNotBeNull($"{path}: the response has no Content-Length header.");
        response.ContentLength.ShouldBe(response.Body.Length, $"{path}: Content-Length differs from the body byte count.");
        response.TransferEncodingChunked.ShouldNotBe(true, $"{path}: the response uses chunked transfer encoding.");
        response.TransferEncodingHeader.ShouldBeNull($"{path}: the response has a Transfer-Encoding header.");
    }

    private async Task<WireResponse> GetAsync(string url, string? acceptEncoding, string label, string? origin = null)
    {
        var response = await WireResponse.GetAsync(host.Client, url, acceptEncoding, origin);
        output.WriteLine(response.Describe(label));
        return response;
    }

    private IReadOnlyList<string> Expected(Endpoint endpoint) =>
        endpoint == Endpoint.Events ? host.Upstream.Events : host.Upstream.Deaths;

    private static string Url(Endpoint endpoint, string reportCode) =>
        endpoint switch
        {
            Endpoint.Events => $"api/events?reportCode={reportCode}&playerId=1&dungeonId=196&v=2",
            _ => $"api/deaths?reportCode={reportCode}&dungeonId=196",
        };
}
