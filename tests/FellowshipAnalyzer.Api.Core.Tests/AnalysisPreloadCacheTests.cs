using System.Text.Json;
using System.Text.Json.Serialization;

using FellowshipAnalyzer.Api.Core;
using FellowshipAnalyzer.Api.Core.Caching;
using FellowshipAnalyzer.Api.GraphQL;
using FellowshipAnalyzer.Core.FellowshipLogs;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IO;

using Shouldly;

using StrawberryShake;

using Xunit;

namespace FellowshipAnalyzer.Api.Core.Tests;

public class AnalysisPreloadCacheTests
{
    private const string ReportCode = "abc123";
    private const int RequestedDungeonId = 353;
    private const double OldReportTime = 1789410696366;

    private sealed record StubDungeon(
        int Id,
        string Name,
        int EncounterID,
        bool? Kill,
        double StartTime,
        double EndTime,
        int? Difficulty,
        IReadOnlyList<int?>? FriendlyPlayers,
        bool? InProgress,
        double? FightPercentage,
        IReadOnlyList<int?>? Modifiers = null)
        : IGetReportMasterData_ReportData_Report_Fights;

    private sealed record StubMasterData(
        IReadOnlyList<IGetReportMasterData_ReportData_Report_MasterData_Abilities?>? Abilities,
        IReadOnlyList<IGetReportMasterData_ReportData_Report_MasterData_Actors?>? Actors)
        : IGetReportMasterData_ReportData_Report_MasterData;

    private sealed record StubReport(
        string Title,
        double StartTime,
        double EndTime,
        IReadOnlyList<IGetReportMasterData_ReportData_Report_Fights?>? Fights,
        IReadOnlyList<IGetReportMasterData_ReportData_Report_TargetFight?>? TargetFight,
        IGetReportMasterData_ReportData_Report_MasterData? MasterData)
        : IGetReportMasterData_ReportData_Report;

    private sealed record StubReportData(IGetReportMasterData_ReportData_Report? Report)
        : IGetReportMasterData_ReportData;

    private sealed record StubResultData(IGetReportMasterData_ReportData? ReportData)
        : IGetReportMasterDataResult;

    private sealed class FakeOperationResult(IGetReportMasterDataResult data)
        : IOperationResult<IGetReportMasterDataResult>
    {
        public IGetReportMasterDataResult? Data => data;

        object? IOperationResult.Data => data;

        public IOperationResultDataInfo? DataInfo => null;

        public IOperationResultDataFactory<IGetReportMasterDataResult> DataFactory =>
            throw new NotSupportedException();

        object IOperationResult.DataFactory => throw new NotSupportedException();

        public Type DataType => typeof(IGetReportMasterDataResult);

        public IReadOnlyList<IClientError> Errors => [];

        public IReadOnlyDictionary<string, object?> Extensions => new Dictionary<string, object?>();

        public IReadOnlyDictionary<string, object?> ContextData => new Dictionary<string, object?>();

        public IOperationResult<IGetReportMasterDataResult> WithData(
            IGetReportMasterDataResult data,
            IOperationResultDataInfo dataInfo) => throw new NotSupportedException();
    }

    private sealed class FakeQuery : IGetReportMasterDataQuery
    {
        public int CallCount { get; private set; }

        public StubReport Report { get; set; } = null!;

        public Task<IOperationResult<IGetReportMasterDataResult>> ExecuteAsync(
            string code,
            IReadOnlyList<int?>? fightIDs,
            bool includeFight,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            IOperationResult<IGetReportMasterDataResult> result =
                new FakeOperationResult(new StubResultData(new StubReportData(Report)));
            return Task.FromResult(result);
        }

        public IObservable<IOperationResult<IGetReportMasterDataResult>> Watch(
            string code,
            IReadOnlyList<int?>? fightIDs,
            bool includeFight,
            ExecutionStrategy? strategy = null) => throw new NotSupportedException();

        public IGetReportMasterDataQuery With(Action<OperationRequest> configure) =>
            throw new NotSupportedException();

        public IGetReportMasterDataQuery WithRequestUri(Uri requestUri) => throw new NotSupportedException();

        public IGetReportMasterDataQuery WithHttpClient(HttpClient httpClient) =>
            throw new NotSupportedException();

        public Type ResultType => typeof(IGetReportMasterDataResult);

        public OperationRequest Create(IReadOnlyDictionary<string, object?>? variables) =>
            throw new NotSupportedException();
    }

    private sealed class FakeApiClient(FakeQuery query) : IFellowshipLogsApiClient
    {
        public IGetCharacterReportsQuery GetCharacterReports => throw new NotSupportedException();

        public IGetDeathsQuery GetDeaths => throw new NotSupportedException();

        public IGetEventsQuery GetEvents => throw new NotSupportedException();

        public IGetReportMasterDataQuery GetReportMasterData => query;

        public IGetSeasonsQuery GetSeasons => throw new NotSupportedException();

        public IGetUsageFactsQuery GetUsageFacts => throw new NotSupportedException();
    }

    private sealed class FakePersistentCache : IPersistentCache
    {
        public Dictionary<(CachePartition Partition, string Key), byte[]> Entries { get; } = [];

        public List<(CachePartition Partition, string Key, PersistentCacheWriteOptions Options)> Writes { get; } = [];

        public ValueTask<PersistentCacheEntry?> GetAsync(CachePartition partition, string key, CancellationToken ct)
        {
            if (!Entries.TryGetValue((partition, key), out var bytes))
            {
                return ValueTask.FromResult<PersistentCacheEntry?>(null);
            }

            var entry = new PersistentCacheEntry(new MemoryStream(bytes), bytes.Length, null, null, []);
            return ValueTask.FromResult<PersistentCacheEntry?>(entry);
        }

        public ValueTask SetAsync(
            CachePartition partition,
            string key,
            ReadOnlyMemory<byte> bytes,
            PersistentCacheWriteOptions options,
            CancellationToken ct)
        {
            Entries[(partition, key)] = bytes.ToArray();
            Writes.Add((partition, key, options));
            return ValueTask.CompletedTask;
        }

        public ValueTask SetStreamAsync(
            CachePartition partition,
            string key,
            Stream payload,
            PersistentCacheWriteOptions options,
            CancellationToken ct) => throw new NotSupportedException();

        public ValueTask RemoveAsync(CachePartition partition, string key, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }

    private sealed class Harness : IDisposable
    {
        private readonly FellowshipLogsRateLimiter _rateLimiter = new(new FellowshipLogsRateLimitOptions());
        private readonly FellowshipLogsUpstreamRateLimiter _upstreamRateLimiter =
            new(new FellowshipLogsUpstreamRateLimitOptions());
        private readonly RecyclableMemoryStreamManager _streamManager = new();

        public Harness(FakeQuery query, FakePersistentCache persistentCache)
        {
            Query = query;
            PersistentCache = persistentCache;
            JsonOptions = CreateJsonOptions();
            Memory = new MemoryCache(new MemoryCacheOptions());
            Handler = new FellowshipLogsApiHandler(
                new FellowshipLogsService(new FakeApiClient(query), _streamManager),
                Memory,
                new FellowshipLogsCacheOptions(),
                _rateLimiter,
                _upstreamRateLimiter,
                JsonOptions,
                persistentCache,
                _streamManager,
                new FakeLifetime(),
                NullLogger<FellowshipLogsApiHandler>.Instance);
        }

        public FakeQuery Query { get; }

        public FakePersistentCache PersistentCache { get; }

        public JsonSerializerOptions JsonOptions { get; }

        public MemoryCache Memory { get; }

        public FellowshipLogsApiHandler Handler { get; }

        public async Task<(string? Cache, AnalysisPreload Preload)> RequestAsync(int? dungeonId)
        {
            var context = new DefaultHttpContext();
            var result = await Handler.GetAnalysisAsync(context, ReportCode, dungeonId, CancellationToken.None);
            var json = result.ShouldBeOfType<JsonHttpResult<AnalysisPreload>>();
            return (context.Response.Headers["X-FellowshipAnalyzer-Cache"].ToString(), json.Value!);
        }

        public void Dispose()
        {
            Memory.Dispose();
            _rateLimiter.Dispose();
            _upstreamRateLimiter.Dispose();
        }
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

    private static StubDungeon Dungeon(int id, bool inProgress = false) =>
        new(id, $"Dungeon {id}", 5, true, OldReportTime, OldReportTime, null, null, inProgress, null);

    private static StubReport Report(params int[] dungeonIds) =>
        new(
            "Report",
            OldReportTime,
            OldReportTime,
            [.. dungeonIds.Select(id => (IGetReportMasterData_ReportData_Report_Fights?)Dungeon(id))],
            null,
            new StubMasterData([], []));

    private static Harness CreateHarness(StubReport report, FakePersistentCache? persistentCache = null) =>
        new(new FakeQuery { Report = report }, persistentCache ?? new FakePersistentCache());

    private static void ReplaceStoredPreloads(Harness harness, AnalysisPreload stale, bool memory, bool persistent)
    {
        if (memory)
        {
            foreach (var key in harness.Memory.Keys.ToList())
            {
                harness.Memory.Set(key, stale);
            }
        }

        if (persistent)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(stale, harness.JsonOptions);
            foreach (var key in harness.PersistentCache.Entries.Keys.ToList())
            {
                harness.PersistentCache.Entries[key] = bytes;
            }
        }
    }

    private static AnalysisPreload StalePreload(Harness harness)
    {
        var fresh = harness.PersistentCache.Entries.Values.First();
        var preload = JsonSerializer.Deserialize<AnalysisPreload>(fresh, harness.JsonOptions)!;
        return preload with { ReportInfo = preload.ReportInfo with { Dungeons = [] } };
    }

    [Fact]
    public async Task GetAnalysis_RefetchesAMemoryCachedPreloadWithoutTheRequestedDungeon()
    {
        using var harness = CreateHarness(Report(RequestedDungeonId));
        await harness.RequestAsync(RequestedDungeonId);
        ReplaceStoredPreloads(harness, StalePreload(harness), memory: true, persistent: true);

        var (cache, preload) = await harness.RequestAsync(RequestedDungeonId);

        cache.ShouldBe("MISS");
        harness.Query.CallCount.ShouldBe(2);
        preload.ReportInfo.Dungeons.ShouldContain(d => d.Id == RequestedDungeonId);
    }

    [Fact]
    public async Task GetAnalysis_RefetchesAPersistentCachedPreloadWithoutTheRequestedDungeon()
    {
        var persistentCache = new FakePersistentCache();
        using var first = CreateHarness(Report(RequestedDungeonId), persistentCache);
        await first.RequestAsync(RequestedDungeonId);
        ReplaceStoredPreloads(first, StalePreload(first), memory: false, persistent: true);
        using var second = new Harness(first.Query, persistentCache);

        var (cache, preload) = await second.RequestAsync(RequestedDungeonId);

        cache.ShouldBe("MISS");
        first.Query.CallCount.ShouldBe(2);
        preload.ReportInfo.Dungeons.ShouldContain(d => d.Id == RequestedDungeonId);
    }

    [Fact]
    public async Task GetAnalysis_StoresAnUpstreamPreloadWithoutTheRequestedDungeonInNeitherCache()
    {
        using var harness = CreateHarness(Report());

        var (firstCache, _) = await harness.RequestAsync(RequestedDungeonId);
        var (secondCache, _) = await harness.RequestAsync(RequestedDungeonId);

        firstCache.ShouldBe("MISS");
        secondCache.ShouldBe("MISS");
        harness.PersistentCache.Writes.ShouldBeEmpty();
        harness.Memory.Count.ShouldBe(0);
        harness.Query.CallCount.ShouldBe(2);
    }

    [Fact]
    public async Task GetAnalysis_ServesAMemoryCachedPreloadWithTheRequestedDungeon()
    {
        using var harness = CreateHarness(Report(RequestedDungeonId));
        await harness.RequestAsync(RequestedDungeonId);

        var (cache, preload) = await harness.RequestAsync(RequestedDungeonId);

        cache.ShouldBe("HIT");
        harness.Query.CallCount.ShouldBe(1);
        preload.ReportInfo.Dungeons.ShouldContain(d => d.Id == RequestedDungeonId);
    }

    [Fact]
    public async Task GetAnalysis_ServesAPersistentCachedPreloadWithTheRequestedDungeon()
    {
        var persistentCache = new FakePersistentCache();
        using var first = CreateHarness(Report(RequestedDungeonId), persistentCache);
        await first.RequestAsync(RequestedDungeonId);
        using var second = new Harness(first.Query, persistentCache);

        var (cache, preload) = await second.RequestAsync(RequestedDungeonId);

        cache.ShouldBe("HIT");
        first.Query.CallCount.ShouldBe(1);
        preload.ReportInfo.Dungeons.ShouldContain(d => d.Id == RequestedDungeonId);
    }

    [Fact]
    public async Task GetAnalysis_ServesTheSecondRequestWithoutDungeonIdFromTheCache()
    {
        using var harness = CreateHarness(Report(RequestedDungeonId));
        await harness.RequestAsync(null);

        var (cache, _) = await harness.RequestAsync(null);

        cache.ShouldBe("HIT");
        harness.Query.CallCount.ShouldBe(1);
    }

    [Fact]
    public async Task GetAnalysis_WritesAPreloadWithoutDungeonsWithTheRecentDuration()
    {
        using var harness = CreateHarness(Report());
        var recentDuration = new FellowshipLogsCacheOptions().RecentReportMetadataCacheDuration;

        await harness.RequestAsync(null);

        var write = harness.PersistentCache.Writes.ShouldHaveSingleItem();
        write.Options.ExpiresAt.ShouldNotBeNull();
        write.Options.ExpiresAt.Value.ShouldBeInRange(
            DateTimeOffset.UtcNow.Add(recentDuration).AddSeconds(-30),
            DateTimeOffset.UtcNow.Add(recentDuration).AddSeconds(30));
    }

    [Fact]
    public async Task GetAnalysis_WritesAnEndedPreloadWithDungeonsWithTheStableDuration()
    {
        using var harness = CreateHarness(Report(RequestedDungeonId));

        await harness.RequestAsync(null);

        var write = harness.PersistentCache.Writes.ShouldHaveSingleItem();
        write.Options.ExpiresAt.ShouldNotBeNull();
        write.Options.ExpiresAt.Value.ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddDays(29));
    }
}
