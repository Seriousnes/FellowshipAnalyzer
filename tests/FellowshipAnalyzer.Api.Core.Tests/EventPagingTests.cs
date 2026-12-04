using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;

using FellowshipAnalyzer.Api.Core.Caching;
using FellowshipAnalyzer.Api.GraphQL;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IO;

using Shouldly;

using Xunit;

namespace FellowshipAnalyzer.Api.Core.Tests;

public class EventPagingTests
{
    private const string ReportCode = "MY91KkT7NwrFfmWt";
    private const int DungeonId = 196;
    private const int PlayerId = 1;

    public enum UpstreamFailure
    {
        GraphQLErrors,
        HttpServerError,
    }

    [Fact]
    public async Task Events_OverThreePages_ReturnsEverySourceEventOnceInOrder_AndPagesWithTheDungeonEndTime()
    {
        using var harness = new Harness(pageSize: 10);
        harness.Upstream.Events.AddRange(Events(25));

        var response = await harness.GetEventsAsync();

        response.Events().ShouldBe(harness.Upstream.Events.Select(e => e.Json));

        var requests = harness.Upstream.Requests("GetEvents");
        requests.Count.ShouldBe(3);
        requests[0].Double("startTime").ShouldBe(0);
        requests[0].Double("endTime").ShouldBe(0);
        requests[0].Bool("includeDungeon").ShouldBeTrue();
        for (var i = 1; i < requests.Count; i++)
        {
            requests[i].Double("startTime").ShouldBe(harness.Upstream.NextPageTimestamps[i - 1]!.Value);
            requests[i].Double("endTime").ShouldBe(harness.Upstream.DungeonEndTime);
            requests[i].Bool("includeDungeon").ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Events_PageBoundaryInsideOneTimestamp_ReturnsEveryEventOnce_IncludingByteIdenticalEvents()
    {
        using var harness = new Harness(pageSize: 3);
        harness.Upstream.Events.AddRange(
        [
            Event(100, 1),
            Event(200, 2),
            Event(300, 3),
            Event(300, 4),
            Event(300, 5),
            Event(300, 5),
            Event(400, 6),
            Event(500, 7),
            Event(500, 7),
            Event(600, 8),
        ]);

        var response = await harness.GetEventsAsync();

        response.Events().ShouldBe(harness.Upstream.Events.Select(e => e.Json));
        harness.Upstream.Requests("GetEvents").Count.ShouldBeGreaterThan(1);
    }

    [Fact]
    public async Task Events_DungeonFittingOnePage_MakesOneUpstreamRequest()
    {
        using var harness = new Harness(pageSize: 100);
        harness.Upstream.Events.AddRange(Events(25));

        var response = await harness.GetEventsAsync();

        response.Events().ShouldBe(harness.Upstream.Events.Select(e => e.Json));
        harness.Upstream.Requests("GetEvents").Count.ShouldBe(1);
    }

    [Fact]
    public async Task Events_CompleteMultiPagePayload_IsCachedGzipped_AndServedAsHitWithoutUpstream()
    {
        using var harness = new Harness(pageSize: 10);
        harness.Upstream.Events.AddRange(Events(25));

        var miss = await harness.GetEventsAsync();

        miss.Events().ShouldBe(harness.Upstream.Events.Select(e => e.Json));
        miss.CacheStatus.ShouldBe("MISS");
        miss.CacheControl.ShouldStartWith("public, max-age=");
        var write = harness.Cache.Writes.ShouldHaveSingleItem();
        write.Partition.ShouldBe(CachePartition.Events);
        write.Options.ContentEncoding.ShouldBe("gzip");
        Decompress(write.Bytes).ShouldBe(miss.Body);

        var upstreamRequests = harness.Upstream.AllRequests.Count;
        var hit = await harness.GetEventsAsync();

        hit.CacheStatus.ShouldBe("HIT");
        hit.Body.ShouldBe(miss.Body);
        harness.Upstream.AllRequests.Count.ShouldBe(upstreamRequests);
    }

    [Fact]
    public async Task Events_RequestAcceptingGzip_ReceivesTheCompletePayloadGzipEncoded_OnMissAndOnHit()
    {
        using var harness = new Harness(pageSize: 10);
        harness.Upstream.Events.AddRange(Events(25));
        var identity = await harness.GetEventsAsync();
        harness.Cache.Clear();

        var miss = await harness.GetEventsAsync(acceptEncoding: "gzip, deflate, br");
        var hit = await harness.GetEventsAsync(acceptEncoding: "gzip, deflate, br");

        miss.CacheStatus.ShouldBe("MISS");
        miss.ContentEncoding.ShouldBe("gzip");
        Decompress(miss.Body).ShouldBe(identity.Body);
        hit.CacheStatus.ShouldBe("HIT");
        hit.ContentEncoding.ShouldBe("gzip");
        Decompress(hit.Body).ShouldBe(identity.Body);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("br")]
    [InlineData("gzip;q=0, br")]
    public async Task Events_RequestNotAcceptingGzip_ReceivesTheCompletePayloadUnencoded_OnMissAndOnHit(string? acceptEncoding)
    {
        using var harness = new Harness(pageSize: 10);
        harness.Upstream.Events.AddRange(Events(25));

        var miss = await harness.GetEventsAsync(acceptEncoding);
        var hit = await harness.GetEventsAsync(acceptEncoding);

        miss.ContentEncoding.ShouldBeEmpty();
        miss.Events().ShouldBe(harness.Upstream.Events.Select(e => e.Json));
        hit.CacheStatus.ShouldBe("HIT");
        hit.ContentEncoding.ShouldBeEmpty();
        hit.Body.ShouldBe(miss.Body);
    }

    [Theory]
    [InlineData(UpstreamFailure.GraphQLErrors)]
    [InlineData(UpstreamFailure.HttpServerError)]
    public async Task Events_FailureOnFollowUpPage_Throws_CachesNothing_AndNextRequestReturnsCompletePayload(UpstreamFailure failure)
    {
        using var harness = new Harness(pageSize: 10);
        harness.Upstream.Events.AddRange(Events(25));
        harness.Upstream.FailOn("GetEvents", requestNumber: 2, failure);

        await Should.ThrowAsync<Exception>(() => harness.GetEventsAsync());
        harness.Cache.Writes.ShouldBeEmpty();

        harness.Upstream.ClearFailures();
        var response = await harness.GetEventsAsync();

        response.CacheStatus.ShouldBe("MISS");
        response.Events().ShouldBe(harness.Upstream.Events.Select(e => e.Json));
    }

    [Fact]
    public async Task Events_InProgressDungeonOverSeveralPages_ReturnsEveryPage_WithNoStore_AndCachesNothing()
    {
        using var harness = new Harness(pageSize: 10);
        harness.Upstream.InProgress = true;
        harness.Upstream.Events.AddRange(Events(25));

        var response = await harness.GetEventsAsync();

        response.InProgress().ShouldBeTrue();
        response.Events().ShouldBe(harness.Upstream.Events.Select(e => e.Json));
        response.CacheControl.ShouldBe("no-store");
        harness.Cache.Writes.ShouldBeEmpty();
        harness.Upstream.Requests("GetEvents").Count.ShouldBe(3);
    }

    [Fact]
    public async Task Events_NextPageTimestampNotAdvancing_Throws_AndCachesNothing()
    {
        using var harness = new Harness(pageSize: 10);
        harness.Upstream.Events.AddRange(Events(25));
        harness.Upstream.StallOn("GetEvents", requestNumber: 2);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.GetEventsAsync());

        harness.Cache.Writes.ShouldBeEmpty();
    }

    [Fact]
    public async Task Deaths_BothStreamsOverSeveralPages_ReturnEveryEnemyDeathThenEveryFriendlyDeath_RequestingOnlyStreamsWithANextPage()
    {
        using var harness = new Harness(pageSize: 10);
        harness.Upstream.EnemyDeaths.AddRange(Events(25, firstId: 1000));
        harness.Upstream.FriendlyDeaths.AddRange(Events(15, firstId: 2000));

        var response = await harness.GetDeathsAsync();

        response.Events().ShouldBe(
            harness.Upstream.EnemyDeaths.Concat(harness.Upstream.FriendlyDeaths).Select(e => e.Json));

        var requests = harness.Upstream.Requests("GetDeaths");
        requests.Count.ShouldBe(3);

        requests[0].Bool("includeDungeon").ShouldBeTrue();
        requests[0].Bool("includeEnemyDeaths").ShouldBeTrue();
        requests[0].Bool("includeFriendlyDeaths").ShouldBeTrue();
        requests[0].Double("enemyDeathsStartTime").ShouldBe(0);
        requests[0].Double("friendlyDeathsStartTime").ShouldBe(0);
        requests[0].Double("endTime").ShouldBe(0);

        requests[1].Bool("includeDungeon").ShouldBeFalse();
        requests[1].Bool("includeEnemyDeaths").ShouldBeTrue();
        requests[1].Bool("includeFriendlyDeaths").ShouldBeTrue();
        requests[1].Double("enemyDeathsStartTime").ShouldBe(harness.Upstream.EnemyDeaths[10].Timestamp);
        requests[1].Double("friendlyDeathsStartTime").ShouldBe(harness.Upstream.FriendlyDeaths[10].Timestamp);
        requests[1].Double("endTime").ShouldBe(harness.Upstream.DungeonEndTime);

        requests[2].Bool("includeDungeon").ShouldBeFalse();
        requests[2].Bool("includeEnemyDeaths").ShouldBeTrue();
        requests[2].Bool("includeFriendlyDeaths").ShouldBeFalse();
        requests[2].Double("enemyDeathsStartTime").ShouldBe(harness.Upstream.EnemyDeaths[20].Timestamp);
        requests[2].Double("endTime").ShouldBe(harness.Upstream.DungeonEndTime);

        harness.Cache.Writes.ShouldHaveSingleItem().Partition.ShouldBe(CachePartition.Events);
    }

    [Fact]
    public async Task Deaths_OnePageStreams_MakeOneUpstreamRequest()
    {
        using var harness = new Harness(pageSize: 100);
        harness.Upstream.EnemyDeaths.AddRange(Events(5, firstId: 1000));
        harness.Upstream.FriendlyDeaths.AddRange(Events(3, firstId: 2000));

        var response = await harness.GetDeathsAsync();

        response.Events().ShouldBe(
            harness.Upstream.EnemyDeaths.Concat(harness.Upstream.FriendlyDeaths).Select(e => e.Json));
        harness.Upstream.Requests("GetDeaths").Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(UpstreamFailure.GraphQLErrors)]
    [InlineData(UpstreamFailure.HttpServerError)]
    public async Task Deaths_FailureOnFollowUpPage_Throws_AndCachesNothing(UpstreamFailure failure)
    {
        using var harness = new Harness(pageSize: 10);
        harness.Upstream.EnemyDeaths.AddRange(Events(25, firstId: 1000));
        harness.Upstream.FriendlyDeaths.AddRange(Events(5, firstId: 2000));
        harness.Upstream.FailOn("GetDeaths", requestNumber: 2, failure);

        await Should.ThrowAsync<Exception>(() => harness.GetDeathsAsync());

        harness.Cache.Writes.ShouldBeEmpty();
    }

    private static List<SourceEvent> Events(int count, int firstId = 1) =>
        Enumerable.Range(0, count).Select(i => Event(1000 + (i * 250), firstId + i)).ToList();

    private static SourceEvent Event(double timestamp, int id) =>
        new(timestamp, $$"""{"timestamp":{{Format(timestamp)}},"type":"cast","sourceID":{{PlayerId}},"id":{{id}}}""");

    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static byte[] Decompress(byte[] gzip)
    {
        using var input = new GZipStream(new MemoryStream(gzip), CompressionMode.Decompress);
        using var output = new MemoryStream();
        input.CopyTo(output);
        return output.ToArray();
    }

    private sealed record SourceEvent(double Timestamp, string Json);

    private sealed record UpstreamRequest(string OperationName, JsonElement Variables)
    {
        public double Double(string name) => Variables.GetProperty(name).GetDouble();

        public bool Bool(string name) => Variables.GetProperty(name).GetBoolean();
    }

    private sealed record ApiResponse(byte[] Body, string CacheControl, string CacheStatus, string ContentEncoding)
    {
        public IEnumerable<string> Events()
        {
            using var document = JsonDocument.Parse(Body);
            return document.RootElement.GetProperty("events").EnumerateArray().Select(e => e.GetRawText()).ToList();
        }

        public bool InProgress()
        {
            using var document = JsonDocument.Parse(Body);
            return document.RootElement.GetProperty("inProgress").GetBoolean();
        }
    }

    private sealed class Harness : IDisposable
    {
        private readonly ServiceProvider _services;
        private readonly FellowshipLogsApiHandler _handler;

        public Harness(int pageSize)
        {
            Upstream = new FakeUpstream(pageSize);

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddFellowshipLogsApiClient()
                .ConfigureHttpClient(
                    client => client.BaseAddress = new Uri("https://upstream.test/graphql"),
                    http => http.ConfigurePrimaryHttpMessageHandler(() => Upstream));
            _services = services.BuildServiceProvider();

            var streams = new RecyclableMemoryStreamManager();
            _handler = new FellowshipLogsApiHandler(
                new FellowshipLogsService(_services.GetRequiredService<IFellowshipLogsApiClient>(), streams),
                new MemoryCache(new MemoryCacheOptions()),
                new FellowshipLogsCacheOptions(),
                new FellowshipLogsRateLimiter(new FellowshipLogsRateLimitOptions()),
                new FellowshipLogsUpstreamRateLimiter(new FellowshipLogsUpstreamRateLimitOptions()),
                new JsonSerializerOptions(),
                Cache,
                streams,
                new FakeApplicationLifetime(),
                NullLogger<FellowshipLogsApiHandler>.Instance);
        }

        public FakeUpstream Upstream { get; }

        public FakePersistentCache Cache { get; } = new();

        public Task<ApiResponse> GetEventsAsync(string? acceptEncoding = null) =>
            ExecuteAsync(
                context => _handler.GetEventsAsync(context, ReportCode, PlayerId, DungeonId, CancellationToken.None),
                acceptEncoding);

        public Task<ApiResponse> GetDeathsAsync() =>
            ExecuteAsync(
                context => _handler.GetDeathsAsync(context, ReportCode, DungeonId, CancellationToken.None),
                acceptEncoding: null);

        private async Task<ApiResponse> ExecuteAsync(Func<HttpContext, Task<IResult>> endpoint, string? acceptEncoding)
        {
            var body = new MemoryStream();
            var context = new DefaultHttpContext { RequestServices = _services };
            context.Response.Body = body;
            if (acceptEncoding is not null)
            {
                context.Request.Headers.AcceptEncoding = acceptEncoding;
            }

            var result = await endpoint(context);
            await result.ExecuteAsync(context);

            return new ApiResponse(
                body.ToArray(),
                context.Response.Headers.CacheControl.ToString(),
                context.Response.Headers["X-FellowshipAnalyzer-Cache"].ToString(),
                context.Response.Headers.ContentEncoding.ToString());
        }

        public void Dispose() => _services.Dispose();
    }

    private sealed class FakeUpstream(int pageSize) : HttpMessageHandler
    {
        private readonly List<UpstreamRequest> _requests = [];
        private readonly Dictionary<(string Operation, int RequestNumber), UpstreamFailure> _failures = [];
        private readonly HashSet<(string Operation, int RequestNumber)> _stalls = [];

        public List<SourceEvent> Events { get; } = [];

        public List<SourceEvent> EnemyDeaths { get; } = [];

        public List<SourceEvent> FriendlyDeaths { get; } = [];

        public List<double?> NextPageTimestamps { get; } = [];

        public bool InProgress { get; set; }

        public double DungeonEndTime =>
            Events.Concat(EnemyDeaths).Concat(FriendlyDeaths).Select(e => e.Timestamp).DefaultIfEmpty(0).Max() + 100;

        public IReadOnlyList<UpstreamRequest> AllRequests => _requests;

        public List<UpstreamRequest> Requests(string operation) =>
            _requests.Where(r => r.OperationName == operation).ToList();

        public void FailOn(string operation, int requestNumber, UpstreamFailure failure) =>
            _failures[(operation, requestNumber)] = failure;

        public void StallOn(string operation, int requestNumber) => _stalls.Add((operation, requestNumber));

        public void ClearFailures() => _failures.Clear();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var root = document.RootElement;
            var operation = root.TryGetProperty("operationName", out var name) && name.GetString() is { } named
                ? named
                : OperationFromQuery(root.GetProperty("query").GetString()!);
            var variables = root.GetProperty("variables").Clone();

            var upstreamRequest = new UpstreamRequest(operation, variables);
            _requests.Add(upstreamRequest);
            var requestNumber = Requests(operation).Count;

            if (_failures.TryGetValue((operation, requestNumber), out var failure))
            {
                return failure switch
                {
                    UpstreamFailure.GraphQLErrors => Json("""{"errors":[{"message":"Upstream failure."}],"data":null}"""),
                    _ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
                    {
                        Content = new StringContent("Internal Server Error", Encoding.UTF8, "text/plain"),
                    },
                };
            }

            var stall = _stalls.Contains((operation, requestNumber));
            var report = operation switch
            {
                "GetEvents" => EventsReport(upstreamRequest, stall),
                "GetDeaths" => DeathsReport(upstreamRequest, stall),
                "GetUsageFacts" => """{"__typename":"Report","fights":[],"masterData":null}""",
                _ => throw new InvalidOperationException($"Unexpected operation {operation}."),
            };

            return Json("""{"data":{"reportData":{"__typename":"ReportData","report":""" + report + "}}}");
        }

        private string EventsReport(UpstreamRequest request, bool stall)
        {
            var report = new StringBuilder("""{"__typename":"Report",""");
            AppendDungeon(report, request);
            report.Append("\"events\":");
            var startTime = request.Double("startTime");
            var nextPageTimestamp = AppendPage(report, Events, startTime, request.Double("endTime"), stall);
            NextPageTimestamps.Add(nextPageTimestamp);
            report.Append('}');
            return report.ToString();
        }

        private string DeathsReport(UpstreamRequest request, bool stall)
        {
            var report = new StringBuilder("""{"__typename":"Report",""");
            AppendDungeon(report, request);
            var endTime = request.Double("endTime");
            if (request.Bool("includeEnemyDeaths"))
            {
                report.Append("\"enemyDeaths\":");
                AppendPage(report, EnemyDeaths, request.Double("enemyDeathsStartTime"), endTime, stall);
                report.Append(',');
            }
            if (request.Bool("includeFriendlyDeaths"))
            {
                report.Append("\"friendlyDeaths\":");
                AppendPage(report, FriendlyDeaths, request.Double("friendlyDeathsStartTime"), endTime, stall);
                report.Append(',');
            }
            report.Length--;
            report.Append('}');
            return report.ToString();
        }

        private void AppendDungeon(StringBuilder report, UpstreamRequest request)
        {
            if (request.Bool("includeDungeon"))
            {
                report.Append($$"""
                    "fights":[{"__typename":"ReportFight","inProgress":{{(InProgress ? "true" : "false")}},"endTime":{{Format(DungeonEndTime)}}}],
                    """);
            }
        }

        private double? AppendPage(StringBuilder report, List<SourceEvent> source, double startTime, double endTime, bool stall)
        {
            List<SourceEvent> range = (startTime, endTime) switch
            {
                (0, 0) => source,
                (> 0, 0) => [],
                _ => source.Where(e => e.Timestamp >= startTime && e.Timestamp <= endTime).ToList(),
            };

            var count = Math.Min(pageSize, range.Count);
            while (count > 0 && count < range.Count && range[count].Timestamp == range[count - 1].Timestamp)
            {
                count++;
            }

            double? nextPageTimestamp = count < range.Count ? range[count].Timestamp : null;
            if (stall)
            {
                nextPageTimestamp = startTime;
            }

            report.Append("""{"__typename":"ReportEventPaginator","data":[""");
            report.AppendJoin(',', range.Take(count).Select(e => e.Json));
            report.Append("],\"nextPageTimestamp\":");
            report.Append(nextPageTimestamp is { } next ? Format(next) : "null");
            report.Append('}');
            return nextPageTimestamp;
        }

        private static string OperationFromQuery(string query) =>
            query.Split(['(', '{', ' '], StringSplitOptions.RemoveEmptyEntries)[1];

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private sealed class FakePersistentCache : IPersistentCache
    {
        private readonly Dictionary<(CachePartition, string), Write> _entries = [];

        public List<Write> Writes { get; } = [];

        public ValueTask<PersistentCacheEntry?> GetAsync(CachePartition partition, string key, CancellationToken ct) =>
            ValueTask.FromResult(
                _entries.TryGetValue((partition, key), out var write)
                    ? new PersistentCacheEntry(
                        new MemoryStream(write.Bytes),
                        write.Bytes.Length,
                        write.Options.ExpiresAt,
                        write.Options.ContentEncoding,
                        [])
                    : null);

        public ValueTask SetAsync(CachePartition partition, string key, ReadOnlyMemory<byte> bytes, PersistentCacheWriteOptions options, CancellationToken ct)
        {
            var write = new Write(partition, key, bytes.ToArray(), options);
            Writes.Add(write);
            _entries[(partition, key)] = write;
            return ValueTask.CompletedTask;
        }

        public ValueTask SetStreamAsync(CachePartition partition, string key, Stream payload, PersistentCacheWriteOptions options, CancellationToken ct) =>
            throw new NotSupportedException();

        public ValueTask RemoveAsync(CachePartition partition, string key, CancellationToken ct)
        {
            _entries.Remove((partition, key));
            return ValueTask.CompletedTask;
        }

        public void Clear() => _entries.Clear();

        public sealed record Write(CachePartition Partition, string Key, byte[] Bytes, PersistentCacheWriteOptions Options);
    }

    private sealed class FakeApplicationLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }
}
