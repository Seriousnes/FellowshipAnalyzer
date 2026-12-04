using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using FellowshipAnalyzer.Api.Core.Caching;
using FellowshipAnalyzer.Api.GraphQL;
using FellowshipAnalyzer.Core.FellowshipLogs;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IO;

using Shouldly;

using Xunit;

namespace FellowshipAnalyzer.Api.Core.Tests;

public class SeasonsTests
{
    private const string ReportCode = "MY91KkT7NwrFfmWt";
    private const string OtherReportCode = "Zq4LbT2xVhRk8NwP";
    private const string SeasonsKey = "seasons";

    private static readonly int[] HalloweenResetEncounters =
        [150007, 150013, 150006, 150025, 150024, 150012, 150021, 50029, 50031, 36, 50030];

    private static readonly int[] EarlyAccessSeason3Encounters =
        [100007, 100023, 100005, 100013, 100006, 100011, 100025, 100015, 100024, 100012, 100021, 100008, 29, 31, 30];

    private static readonly string OpenSeasonsJson =
        $"[{Zone(4, "Halloween Reset", frozen: false, HalloweenResetEncounters)},{Zone(3, "Early Access Season 3", frozen: true, EarlyAccessSeason3Encounters)}]";

    private static readonly string FrozenSeasonsJson =
        $"[{Zone(4, "Halloween Reset", frozen: true, HalloweenResetEncounters)},{Zone(3, "Early Access Season 3", frozen: true, EarlyAccessSeason3Encounters)}]";

    [Fact]
    public async Task Analysis_HasTheSeasonsFromUpstream()
    {
        using var harness = new Harness();

        var preload = await harness.GetAnalysisAsync(ReportCode);

        var seasons = preload.ReportInfo.Seasons.ShouldNotBeNull();
        seasons.All.Select(season => season.Id).ShouldBe(new[] { 4, 3 });
        seasons.Current.ShouldNotBeNull().Id.ShouldBe(4);
        seasons.All[0].Name.ShouldBe("Halloween Reset");
        seasons.All[0].EncounterIds.ShouldBe(HalloweenResetEncounters);
        seasons.All[1].Frozen.ShouldBeTrue();
        seasons.All[1].EncounterIds.ShouldBe(EarlyAccessSeason3Encounters);
    }

    [Fact]
    public async Task TwoReports_MakeOneSeasonsUpstreamRequest()
    {
        using var harness = new Harness();

        var first = await harness.GetAnalysisAsync(ReportCode);
        var second = await harness.GetAnalysisAsync(OtherReportCode);

        first.ReportInfo.Seasons.ShouldNotBeNull();
        second.ReportInfo.Seasons.ShouldNotBeNull();
        harness.Upstream.RequestCount("GetReportMasterData").ShouldBe(2);
        harness.Upstream.RequestCount("GetSeasons").ShouldBe(1);
    }

    [Fact]
    public async Task SeasonsInThePersistentCache_AreServedWithoutAnUpstreamRequest()
    {
        using var harness = new Harness();
        var cached = new SeasonList([new Season(4, "Halloween Reset", false, [.. HalloweenResetEncounters])]);
        await harness.Cache.SetAsync(
            CachePartition.Metadata,
            SeasonsKey,
            JsonSerializer.SerializeToUtf8Bytes(cached, Harness.JsonOptions),
            new PersistentCacheWriteOptions(DateTimeOffset.UtcNow.AddMinutes(30), "application/json", null),
            CancellationToken.None);

        var preload = await harness.GetAnalysisAsync(ReportCode);

        harness.Upstream.RequestCount("GetSeasons").ShouldBe(0);
        var seasons = preload.ReportInfo.Seasons.ShouldNotBeNull();
        seasons.Current.ShouldNotBeNull().Id.ShouldBe(4);
        seasons.Current.EncounterIds.ShouldBe(HalloweenResetEncounters);
    }

    [Fact]
    public async Task UpstreamSeasons_AreWrittenToThePersistentCacheForOneHour()
    {
        using var harness = new Harness();

        await harness.GetAnalysisAsync(ReportCode);

        var write = harness.Cache.Writes.Where(w => w.Key == SeasonsKey).ShouldHaveSingleItem();
        write.Partition.ShouldBe(CachePartition.Metadata);
        write.Options.ExpiresAt.ShouldNotBeNull().ShouldBe(
            DateTimeOffset.UtcNow.AddHours(1), TimeSpan.FromMinutes(1));
        var stored = JsonSerializer.Deserialize<SeasonList>(write.Bytes, Harness.JsonOptions).ShouldNotBeNull();
        stored.Current.ShouldNotBeNull().Id.ShouldBe(4);
    }

    [Fact]
    public async Task CachedAnalysisPreloads_HaveNoSeasons()
    {
        using var harness = new Harness();

        var preload = await harness.GetAnalysisAsync(ReportCode);

        preload.ReportInfo.Seasons.ShouldNotBeNull();
        var blob = harness.Cache.Writes.Where(w => w.Key == $"analysis/{ReportCode}").ShouldHaveSingleItem();
        Encoding.UTF8.GetString(blob.Bytes).ShouldNotContain("\"seasons\"");
        harness.MemoryCache.TryGetValue($"analysis:{ReportCode}", out AnalysisPreload? memoryPreload).ShouldBeTrue();
        memoryPreload.ShouldNotBeNull().ReportInfo.Seasons.ShouldBeNull();
    }

    [Fact]
    public async Task SeasonsUpstreamFailure_ReturnsThePreloadWithoutSeasons_CachesNoSeasons_AndAsksAgain()
    {
        using var harness = new Harness();
        harness.Upstream.FailSeasons = true;

        var preload = await harness.GetAnalysisAsync(ReportCode);

        preload.ReportInfo.Code.ShouldBe(ReportCode);
        preload.MasterData.ShouldNotBeNull();
        preload.ReportInfo.Seasons.ShouldBeNull();
        harness.Cache.Writes.ShouldNotContain(w => w.Key == SeasonsKey);

        await harness.GetAnalysisAsync(ReportCode);

        harness.Upstream.RequestCount("GetSeasons").ShouldBe(2);
    }

    [Fact]
    public async Task EveryZoneFrozen_ReturnsTheSeasonsWithNoCurrent_CachesNothing_AndAsksAgain()
    {
        using var harness = new Harness();
        harness.Upstream.ZonesJson = FrozenSeasonsJson;

        var preload = await harness.GetAnalysisAsync(ReportCode);

        var seasons = preload.ReportInfo.Seasons.ShouldNotBeNull();
        seasons.All.Count.ShouldBe(2);
        seasons.Current.ShouldBeNull();
        harness.Cache.Writes.ShouldNotContain(w => w.Key == SeasonsKey);
        harness.MemoryCache.TryGetValue(SeasonsKey, out _).ShouldBeFalse();

        await harness.GetAnalysisAsync(ReportCode);

        harness.Upstream.RequestCount("GetSeasons").ShouldBe(2);
    }

    [Fact]
    public async Task UpstreamPermitTakenByTheAnalysisFetch_ReturnsNoSeasons_WithoutASeasonsRequest()
    {
        using var harness = new Harness(upstreamPermitLimit: 1);

        var preload = await harness.GetAnalysisAsync(ReportCode);

        preload.MasterData.ShouldNotBeNull();
        preload.ReportInfo.Seasons.ShouldBeNull();
        harness.Upstream.RequestCount("GetReportMasterData").ShouldBe(1);
        harness.Upstream.RequestCount("GetSeasons").ShouldBe(0);
    }

    [Fact]
    public async Task NullZonesAndNullEncounters_AreSkipped()
    {
        using var harness = new Harness();
        harness.Upstream.ZonesJson =
            """[null,{"__typename":"Zone","id":4,"name":"Halloween Reset","frozen":false,"encounters":[{"__typename":"Encounter","id":150007},null,{"__typename":"Encounter","id":36}]},null]""";

        var preload = await harness.GetAnalysisAsync(ReportCode);

        var season = preload.ReportInfo.Seasons.ShouldNotBeNull().All.ShouldHaveSingleItem();
        season.Id.ShouldBe(4);
        season.EncounterIds.ShouldBe(new[] { 150007, 36 });
    }

    private static string Zone(int id, string name, bool frozen, int[] encounters) =>
        $$"""{"__typename":"Zone","id":{{id}},"name":"{{name}}","frozen":{{(frozen ? "true" : "false")}},"encounters":[{{string.Join(',', encounters.Select(encounter => $$"""{"__typename":"Encounter","id":{{encounter}}}"""))}}]}""";

    private sealed class Harness : IDisposable
    {
        private readonly ServiceProvider _services;
        private readonly FellowshipLogsApiHandler _handler;
        private readonly FellowshipLogsRateLimiter _rateLimiter;
        private readonly FellowshipLogsUpstreamRateLimiter _upstreamRateLimiter;

        public Harness(int upstreamPermitLimit = 120)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddFellowshipLogsApiClient()
                .ConfigureHttpClient(
                    client => client.BaseAddress = new Uri("https://upstream.test/graphql"),
                    http => http.ConfigurePrimaryHttpMessageHandler(() => Upstream));
            _services = services.BuildServiceProvider();

            _rateLimiter = new FellowshipLogsRateLimiter(new FellowshipLogsRateLimitOptions());
            _upstreamRateLimiter = new FellowshipLogsUpstreamRateLimiter(
                new FellowshipLogsUpstreamRateLimitOptions { PermitLimit = upstreamPermitLimit });

            var streams = new RecyclableMemoryStreamManager();
            _handler = new FellowshipLogsApiHandler(
                new FellowshipLogsService(_services.GetRequiredService<IFellowshipLogsApiClient>(), streams),
                MemoryCache,
                new FellowshipLogsCacheOptions(),
                _rateLimiter,
                _upstreamRateLimiter,
                JsonOptions,
                Cache,
                streams,
                new FakeApplicationLifetime(),
                NullLogger<FellowshipLogsApiHandler>.Instance);
        }

        public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

        public FakeUpstream Upstream { get; } = new();

        public FakePersistentCache Cache { get; } = new();

        public MemoryCache MemoryCache { get; } = new(new MemoryCacheOptions());

        public async Task<AnalysisPreload> GetAnalysisAsync(string reportCode)
        {
            var body = new MemoryStream();
            var context = new DefaultHttpContext { RequestServices = _services };
            context.Response.Body = body;

            var result = await _handler.GetAnalysisAsync(context, reportCode, null, CancellationToken.None);
            await result.ExecuteAsync(context);

            context.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
            return JsonSerializer.Deserialize<AnalysisPreload>(body.ToArray(), JsonOptions).ShouldNotBeNull();
        }

        public void Dispose()
        {
            MemoryCache.Dispose();
            _rateLimiter.Dispose();
            _upstreamRateLimiter.Dispose();
            _services.Dispose();
        }

        private static JsonSerializerOptions CreateJsonOptions()
        {
            var options = new JsonSerializerOptions
            {
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
            };
            options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: true));
            return options;
        }
    }

    private sealed class FakeUpstream : HttpMessageHandler
    {
        private readonly List<string> _operations = [];

        public string ZonesJson { get; set; } = OpenSeasonsJson;

        public bool FailSeasons { get; set; }

        public int RequestCount(string operation) => _operations.Count(o => o == operation);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var root = document.RootElement;
            var operation = root.TryGetProperty("operationName", out var name) && name.GetString() is { } named
                ? named
                : OperationFromQuery(root.GetProperty("query").GetString()!);
            _operations.Add(operation);

            return operation switch
            {
                "GetReportMasterData" => Json(MasterDataResponse),
                "GetSeasons" when FailSeasons => new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("Internal Server Error", Encoding.UTF8, "text/plain"),
                },
                "GetSeasons" => Json("""{"data":{"worldData":{"__typename":"WorldData","zones":""" + ZonesJson + "}}}"),
                _ => throw new InvalidOperationException($"Unexpected operation {operation}."),
            };
        }

        private const string MasterDataResponse =
            """{"data":{"reportData":{"__typename":"ReportData","report":{"__typename":"Report","title":"Report","startTime":1000,"endTime":2000,"fights":[],"masterData":{"__typename":"ReportMasterData","abilities":[],"actors":[]}}}}}""";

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
