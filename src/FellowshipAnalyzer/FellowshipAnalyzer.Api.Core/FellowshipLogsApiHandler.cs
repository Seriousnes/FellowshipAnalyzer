using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.RateLimiting;

using FellowshipAnalyzer.Api.Core.Caching;
using FellowshipAnalyzer.Core.FellowshipLogs;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IO;

namespace FellowshipAnalyzer.Api.Core;

/// <summary>
/// FellowshipLogs API endpoints. Returns <see cref="IResult"/>; the source-generated
/// per-host adapters (Minimal API extension, Functions wrapper) call into these methods.
/// CORS and security headers are applied by the <c>UseFellowshipLogsApi</c> middleware.
/// </summary>
public sealed class FellowshipLogsApiHandler(
    FellowshipLogsService fellowshipLogsService,
    IMemoryCache cache,
    FellowshipLogsCacheOptions cacheOptions,
    FellowshipLogsRateLimiter rateLimiter,
    FellowshipLogsUpstreamRateLimiter upstreamRateLimiter,
    JsonSerializerOptions jsonOptions,
    IPersistentCache persistentCache,
    RecyclableMemoryStreamManager streamManager,
    IHostApplicationLifetime appLifetime,
    ILogger<FellowshipLogsApiHandler> logger)
{
    private const int MaxHeroLength = 32;
    private const int MaxDungeonLength = 64;
    private const string Unknown = "unknown";

    [ApiEndpoint("GET", "events")]
    public async Task<IResult> GetEventsAsync(
        HttpContext context,
        string? reportCode,
        int? playerId,
        int? dungeonId,
        CancellationToken cancellationToken)
    {
        if (await TryApplyRateLimitAsync(context, cancellationToken) is { } limited)
        {
            logger.LogInformation("Events rate limited");
            return limited;
        }

        if (string.IsNullOrWhiteSpace(reportCode))
        {
            return BadRequest("Missing required query parameter 'reportCode'.");
        }
        if (playerId is null)
        {
            return BadRequest("Missing required query parameter 'playerId'.");
        }
        if (dungeonId is null)
        {
            return BadRequest("Missing required query parameter 'dungeonId'.");
        }

        var trimmedReportCode = reportCode.Trim();

        var blobKey = CacheKeys.BlobEvents(trimmedReportCode, playerId.Value, dungeonId.Value);
        var blobEntry = await persistentCache.GetAsync(CachePartition.Events, blobKey, cancellationToken);

        if (blobEntry is not null)
        {
            var stored = await StoredPayloadAsync(context, blobEntry, cancellationToken);
            ApplyCompletedEventsCacheHeaders(context.Response, blobEntry.ExpiresAt, hit: true);
            logger.LogInformation("Events cache=HIT");
            return stored;
        }

        if (TryAcquireUpstream(context) is { } upstreamLimited)
        {
            logger.LogInformation("Events upstream limited");
            return upstreamLimited;
        }

        var usage = await TryGetUsageFactsAsync(
            trimmedReportCode, playerId.Value, dungeonId.Value, cancellationToken);

        var result = await fellowshipLogsService.GetRawEventsAsync(
            trimmedReportCode, playerId.Value, dungeonId.Value, cancellationToken);

        if (!result.InProgress && result.HasEvents)
        {
            var duration = PositiveDuration(cacheOptions.CompletedEventsCacheDuration, TimeSpan.FromDays(30));
            var expiresAt = DateTimeOffset.UtcNow.Add(duration);

            var gzipBytes = CompressGzip(result.JsonBytes, streamManager);

            WriteThroughInBackground(
                persistentCache.SetAsync(
                    CachePartition.Events, blobKey,
                    gzipBytes,
                    new PersistentCacheWriteOptions(
                        ExpiresAt: expiresAt,
                        ContentType: "application/json",
                        ContentEncoding: "gzip"),
                    appLifetime.ApplicationStopping),
                CachePartition.Events, blobKey);

            ApplyCompletedEventsCacheHeaders(context.Response, expiresAt, hit: false);
            logger.LogInformation("Events hero={Hero} dungeon={Dungeon} cache=MISS", usage.Hero, usage.Dungeon);
            return CompletedPayload(context, result.JsonBytes, gzipBytes);
        }
        else
        {
            ApplyNoStoreCacheHeaders(context.Response, hit: false);
            logger.LogInformation("Events hero={Hero} dungeon={Dungeon} cache=NONE inProgress={InProgress} hasEvents={HasEvents}", usage.Hero, usage.Dungeon, result.InProgress, result.HasEvents);
            return Results.Bytes(result.JsonBytes, "application/json");
        }
    }

    [ApiEndpoint("GET", "deaths")]
    public async Task<IResult> GetDeathsAsync(
        HttpContext context,
        string? reportCode,
        int? dungeonId,
        CancellationToken cancellationToken)
    {
        if (await TryApplyRateLimitAsync(context, cancellationToken) is { } limited)
        {
            return limited;
        }

        if (string.IsNullOrWhiteSpace(reportCode))
        {
            return BadRequest("Missing required query parameter 'reportCode'.");
        }
        if (dungeonId is null)
        {
            return BadRequest("Missing required query parameter 'dungeonId'.");
        }

        var trimmedReportCode = reportCode.Trim();

        var blobKey = CacheKeys.BlobDeaths(trimmedReportCode, dungeonId.Value);
        var blobEntry = await persistentCache.GetAsync(CachePartition.Events, blobKey, cancellationToken);

        if (blobEntry is not null)
        {
            var stored = await StoredPayloadAsync(context, blobEntry, cancellationToken);
            ApplyCompletedEventsCacheHeaders(context.Response, blobEntry.ExpiresAt, hit: true);
            return stored;
        }

        if (TryAcquireUpstream(context) is { } upstreamLimited)
        {
            return upstreamLimited;
        }

        var result = await fellowshipLogsService.GetRawDeathsAsync(
            trimmedReportCode, dungeonId.Value, cancellationToken);

        if (!result.InProgress && result.HasEvents)
        {
            var duration = PositiveDuration(cacheOptions.CompletedEventsCacheDuration, TimeSpan.FromDays(30));
            var expiresAt = DateTimeOffset.UtcNow.Add(duration);
            var gzipBytes = CompressGzip(result.JsonBytes, streamManager);

            WriteThroughInBackground(
                persistentCache.SetAsync(
                    CachePartition.Events, blobKey,
                    gzipBytes,
                    new PersistentCacheWriteOptions(
                        ExpiresAt: expiresAt,
                        ContentType: "application/json",
                        ContentEncoding: "gzip"),
                    appLifetime.ApplicationStopping),
                CachePartition.Events, blobKey);

            ApplyCompletedEventsCacheHeaders(context.Response, expiresAt, hit: false);
            return CompletedPayload(context, result.JsonBytes, gzipBytes);
        }

        ApplyNoStoreCacheHeaders(context.Response, hit: false);
        return Results.Bytes(result.JsonBytes, "application/json");
    }

    [ApiEndpoint("GET", "analysis/{reportCode}")]
    public async Task<IResult> GetAnalysisAsync(
        HttpContext context,
        string reportCode,
        int? dungeonId,
        CancellationToken cancellationToken)
    {
        if (await TryApplyRateLimitAsync(context, cancellationToken) is { } limited)
        {
            return limited;
        }

        if (string.IsNullOrWhiteSpace(reportCode))
        {
            return BadRequest("Route parameter 'reportCode' is required.");
        }

        logger.LogInformation("Analysis requested");

        var cacheKey = CacheKeys.Analysis(reportCode, dungeonId);

        if (cache.TryGetValue(cacheKey, out AnalysisPreload? cachedPreload) && cachedPreload is not null
            && HasRequestedDungeon(cachedPreload, dungeonId))
        {
            ApplyNoStoreCacheHeaders(context.Response, hit: true);
            return Json(await WithSeasonsAsync(cachedPreload, cancellationToken));
        }

        var blobKey = CacheKeys.BlobAnalysis(reportCode, dungeonId);
        var blobEntry = await persistentCache.GetAsync(CachePartition.Metadata, blobKey, cancellationToken);
        if (blobEntry is not null)
        {
            AnalysisPreload? blobPreload;
            try
            {
                blobPreload = await JsonSerializer.DeserializeAsync<AnalysisPreload>(
                    blobEntry.Content, jsonOptions, cancellationToken);
            }
            catch (JsonException)
            {
                blobPreload = null;
            }
            await blobEntry.Content.DisposeAsync();

            if (blobPreload is { ReportInfo.Dungeons: not null, MasterData: not null }
                && HasRequestedDungeon(blobPreload, dungeonId))
            {
                cache.Set(cacheKey, blobPreload, CreateAnalysisPreloadCacheEntryOptions(blobPreload, cacheOptions));
                ApplyNoStoreCacheHeaders(context.Response, hit: true);
                return Json(await WithSeasonsAsync(blobPreload, cancellationToken));
            }
        }

        if (TryAcquireUpstream(context) is { } upstreamLimited)
        {
            return upstreamLimited;
        }

        var preload = await fellowshipLogsService.GetReportMasterDataAsync(reportCode, dungeonId, cancellationToken);
        if (!HasRequestedDungeon(preload, dungeonId))
        {
            ApplyNoStoreCacheHeaders(context.Response, hit: false);
            return Json(await WithSeasonsAsync(preload, cancellationToken));
        }

        var analysisDuration = GetAnalysisPreloadCacheDuration(preload, cacheOptions);
        var analysisExpiresAt = DateTimeOffset.UtcNow.Add(analysisDuration);

        cache.Set(cacheKey, preload, CreateAnalysisPreloadCacheEntryOptions(preload, cacheOptions));

        var preloadBytes = JsonSerializer.SerializeToUtf8Bytes(preload, jsonOptions);
        WriteThroughInBackground(
            persistentCache.SetAsync(
                CachePartition.Metadata, blobKey,
                preloadBytes,
                new PersistentCacheWriteOptions(
                    ExpiresAt: analysisExpiresAt,
                    ContentType: "application/json",
                    ContentEncoding: null),
                appLifetime.ApplicationStopping),
            CachePartition.Metadata, blobKey);

        ApplyNoStoreCacheHeaders(context.Response, hit: false);
        return Json(await WithSeasonsAsync(preload, cancellationToken));
    }

    [ApiEndpoint("GET", "character/{id:int}")]
    public async Task<IResult> GetCharacterReportsAsync(
        HttpContext context,
        int id,
        CancellationToken cancellationToken)
    {
        if (await TryApplyRateLimitAsync(context, cancellationToken) is { } limited)
        {
            return limited;
        }

        if (id <= 0)
        {
            return BadRequest("Route parameter 'id' must be a positive integer.");
        }

        logger.LogInformation("Character requested");

        var cacheKey = CacheKeys.Character(id);

        if (cache.TryGetValue(cacheKey, out CharacterReports? cached) && cached is not null)
        {
            ApplyNoStoreCacheHeaders(context.Response, hit: true);
            return Json(cached);
        }

        var blobKey = CacheKeys.BlobCharacter(id);
        var blobEntry = await persistentCache.GetAsync(CachePartition.Metadata, blobKey, cancellationToken);
        if (blobEntry is not null)
        {
            var blobReports = await JsonSerializer.DeserializeAsync<CharacterReports>(
                blobEntry.Content, jsonOptions, cancellationToken);
            await blobEntry.Content.DisposeAsync();

            if (blobReports is not null)
            {
                var characterDuration = PositiveDuration(
                    cacheOptions.RecentReportMetadataCacheDuration,
                    TimeSpan.FromMinutes(10));
                cache.Set(cacheKey, blobReports, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = characterDuration
                });
                ApplyNoStoreCacheHeaders(context.Response, hit: true);
                return Json(blobReports);
            }
        }

        if (TryAcquireUpstream(context) is { } upstreamLimited)
        {
            return upstreamLimited;
        }

        var result = await fellowshipLogsService.GetCharacterReportsAsync(id, cancellationToken);
        var charDuration = PositiveDuration(
            cacheOptions.RecentReportMetadataCacheDuration,
            TimeSpan.FromMinutes(10));
        cache.Set(cacheKey, result, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = charDuration
        });


        var resultBytes = JsonSerializer.SerializeToUtf8Bytes(result, jsonOptions);
        await persistentCache.SetAsync(
            CachePartition.Metadata, blobKey,
            resultBytes,
            new PersistentCacheWriteOptions(
                ExpiresAt: DateTimeOffset.UtcNow.Add(charDuration),
                ContentType: "application/json",
                ContentEncoding: null),
            cancellationToken);

        ApplyNoStoreCacheHeaders(context.Response, hit: false);
        return Json(result);
    }

    private async Task<UsageFacts> TryGetUsageFactsAsync(
        string reportCode, int playerId, int dungeonId, CancellationToken cancellationToken)
    {
        try
        {
            return await fellowshipLogsService.GetUsageFactsAsync(
                reportCode, playerId, dungeonId, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Usage facts lookup failed.");
            return new UsageFacts(null, null);
        }
    }

    private async ValueTask<IResult?> TryApplyRateLimitAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var partitionKey = GetRateLimitPartitionKey(context);
        using var lease = await rateLimiter.AcquireAsync(partitionKey, cancellationToken);
        if (lease.IsAcquired)
        {
            return null;
        }

        if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        return Results.Json(new { error = "Rate limit exceeded." }, jsonOptions, statusCode: 429);
    }

    /// <summary>
    /// Global upstream cap. Checked only on the cache-miss path, immediately before a FellowshipLogs
    /// GraphQL call. Fails fast: returns a 429 result when upstream capacity is exhausted so the
    /// caller short-circuits before spending quota, compute, and a blob write; returns null to
    /// proceed. The fixed-window permit is consumed for the window regardless of lease disposal.
    /// </summary>
    private IResult? TryAcquireUpstream(HttpContext context)
    {
        using var lease = upstreamRateLimiter.AttemptAcquire();
        if (lease.IsAcquired)
        {
            return null;
        }

        if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        return Results.Json(new { error = "Upstream capacity limit reached. Please retry shortly." }, jsonOptions, statusCode: 429);
    }

    /// <summary>
    /// Completed events or deaths payload from the persistent cache. A gzip entry is sent as stored,
    /// with <c>Content-Encoding: gzip</c>, to a request accepting gzip, and decompressed for any other request.
    /// The payload is read whole before the response starts, so the response has a <c>Content-Length</c>.
    /// </summary>
    private async Task<IResult> StoredPayloadAsync(
        HttpContext context, PersistentCacheEntry entry, CancellationToken cancellationToken)
    {
        var storedAsGzip = string.Equals(entry.ContentEncoding, "gzip", StringComparison.OrdinalIgnoreCase);
        var sendAsStored = !storedAsGzip || AcceptsGzip(context.Request);

        var payload = streamManager.GetStream("stored-payload");
        try
        {
            await using Stream source = sendAsStored
                ? entry.Content
                : new GZipStream(entry.Content, CompressionMode.Decompress, leaveOpen: false);
            await source.CopyToAsync(payload, cancellationToken);
        }
        catch
        {
            await payload.DisposeAsync();
            throw;
        }

        if (storedAsGzip)
        {
            context.Response.Headers.Vary = "Accept-Encoding";
            if (sendAsStored)
            {
                context.Response.Headers.ContentEncoding = "gzip";
            }
        }

        payload.Position = 0;
        return Results.Stream(payload, "application/json");
    }

    /// <summary>
    /// Completed events or deaths payload fetched from upstream. A request accepting gzip receives
    /// <paramref name="gzipBytes"/> with <c>Content-Encoding: gzip</c>; any other request receives <paramref name="jsonBytes"/>.
    /// </summary>
    private static IResult CompletedPayload(HttpContext context, byte[] jsonBytes, byte[] gzipBytes)
    {
        context.Response.Headers.Vary = "Accept-Encoding";
        if (AcceptsGzip(context.Request))
        {
            context.Response.Headers.ContentEncoding = "gzip";
            return Results.Bytes(gzipBytes, "application/json");
        }

        return Results.Bytes(jsonBytes, "application/json");
    }

    private static bool AcceptsGzip(HttpRequest request) =>
        request.GetTypedHeaders().AcceptEncoding.Any(encoding =>
            encoding.Quality is not 0
            && (encoding.Value.Equals("gzip", StringComparison.OrdinalIgnoreCase) || encoding.Value == "*"));

    private IResult Json<T>(T value) => Results.Json(value, jsonOptions);

    private static IResult BadRequest(string message) =>
        Results.Json(new { error = message }, statusCode: 400);

    /// <summary>
    /// Observes an already-started persistent-cache write-through without blocking the response.
    /// Failures are logged rather than silently discarded; the write itself is scoped to the
    /// application lifetime by the caller so it survives request teardown.
    /// </summary>
    private void WriteThroughInBackground(ValueTask writeOperation, CachePartition partition, string key)
    {
        _ = ObserveWriteThroughAsync(writeOperation, partition, key);
    }

    private async Task ObserveWriteThroughAsync(ValueTask writeOperation, CachePartition partition, string key)
    {
        try
        {
            await writeOperation;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Persistent cache write-through failed partition={Partition} key={Key}.",
                partition, key);
        }
    }

    private async Task<AnalysisPreload> WithSeasonsAsync(AnalysisPreload preload, CancellationToken cancellationToken) =>
        preload with
        {
            ReportInfo = preload.ReportInfo with { Seasons = await TryGetSeasonsAsync(cancellationToken) }
        };

    private async Task<SeasonList?> TryGetSeasonsAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await GetSeasonsAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Seasons lookup failed.");
            return null;
        }
    }

    private async Task<SeasonList?> GetSeasonsAsync(CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(CacheKeys.Seasons, out SeasonList? cachedSeasons) && cachedSeasons is not null)
        {
            return cachedSeasons;
        }

        var duration = PositiveDuration(cacheOptions.SeasonsCacheDuration, TimeSpan.FromHours(1));

        var blobEntry = await persistentCache.GetAsync(CachePartition.Metadata, CacheKeys.BlobSeasons, cancellationToken);
        if (blobEntry is not null)
        {
            SeasonList? blobSeasons;
            try
            {
                blobSeasons = await JsonSerializer.DeserializeAsync<SeasonList>(
                    blobEntry.Content, jsonOptions, cancellationToken);
            }
            catch (JsonException)
            {
                blobSeasons = null;
            }
            await blobEntry.Content.DisposeAsync();

            if (blobSeasons?.Current is not null)
            {
                var memoryOptions = blobEntry.ExpiresAt is { } blobExpiresAt && blobExpiresAt > DateTimeOffset.UtcNow
                    ? new MemoryCacheEntryOptions { AbsoluteExpiration = blobExpiresAt }
                    : new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = duration };
                cache.Set(CacheKeys.Seasons, blobSeasons, memoryOptions);
                return blobSeasons;
            }
        }

        using var lease = upstreamRateLimiter.AttemptAcquire();
        if (!lease.IsAcquired)
        {
            logger.LogWarning("Seasons upstream limited");
            return null;
        }

        var seasons = await fellowshipLogsService.GetSeasonsAsync(cancellationToken);
        if (seasons.Current is null)
        {
            return seasons;
        }

        cache.Set(CacheKeys.Seasons, seasons, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = duration
        });

        var seasonsBytes = JsonSerializer.SerializeToUtf8Bytes(seasons, jsonOptions);
        WriteThroughInBackground(
            persistentCache.SetAsync(
                CachePartition.Metadata, CacheKeys.BlobSeasons,
                seasonsBytes,
                new PersistentCacheWriteOptions(
                    ExpiresAt: DateTimeOffset.UtcNow.Add(duration),
                    ContentType: "application/json",
                    ContentEncoding: null),
                appLifetime.ApplicationStopping),
            CachePartition.Metadata, CacheKeys.BlobSeasons);

        return seasons;
    }

    private void ApplyCompletedEventsCacheHeaders(HttpResponse response, DateTimeOffset? expiresAt, bool hit)
    {
        var duration = PositiveDuration(cacheOptions.CompletedEventsCacheDuration, TimeSpan.FromDays(30));
        ApplyPublicCacheHeaders(response, duration, expiresAt ?? DateTimeOffset.UtcNow.Add(duration), hit);
    }

    private static void ApplyPublicCacheHeaders(HttpResponse response, TimeSpan duration, DateTimeOffset expiresAt, bool hit)
    {
        response.Headers.CacheControl = $"public, max-age={(int)duration.TotalSeconds}";
        response.Headers["X-FellowshipAnalyzer-Cache"] = hit ? "HIT" : "MISS";
        response.Headers["X-FellowshipAnalyzer-ExpiresAt"] = expiresAt.ToString("O");
    }

    private static void ApplyNoStoreCacheHeaders(HttpResponse response, bool hit)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers["X-FellowshipAnalyzer-Cache"] = hit ? "HIT" : "MISS";
    }

    private static MemoryCacheEntryOptions CreateAnalysisPreloadCacheEntryOptions(
        AnalysisPreload preload,
        FellowshipLogsCacheOptions cacheOptions)
    {
        return new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = GetAnalysisPreloadCacheDuration(preload, cacheOptions)
        };
    }

    private static TimeSpan GetAnalysisPreloadCacheDuration(
        AnalysisPreload preload,
        FellowshipLogsCacheOptions cacheOptions)
    {
        if (preload.ReportInfo.Dungeons.Count == 0
            || preload.ReportInfo.Dungeons.Any(dungeon => dungeon.InProgress)
            || ReportEndedRecently(preload.ReportInfo, cacheOptions.RecentReportWindow))
        {
            return PositiveDuration(cacheOptions.RecentReportMetadataCacheDuration, TimeSpan.FromMinutes(10));
        }

        return PositiveDuration(cacheOptions.StableReportMetadataCacheDuration, TimeSpan.FromDays(30));
    }

    private static bool HasRequestedDungeon(AnalysisPreload preload, int? dungeonId)
    {
        return dungeonId is null
            || preload.ReportInfo.Dungeons.Any(dungeon => dungeon.Id == dungeonId);
    }

    private static bool ReportEndedRecently(ReportInfo reportInfo, TimeSpan recentWindow)
    {
        if (reportInfo.EndTime is null)
        {
            return true;
        }

        var reportEnd = TryReadUnixTimestamp(reportInfo.EndTime.Value);
        if (reportEnd is null)
        {
            return true;
        }

        var window = PositiveDuration(recentWindow, TimeSpan.FromHours(2));
        return DateTimeOffset.UtcNow - reportEnd.Value < window;
    }

    private static DateTimeOffset? TryReadUnixTimestamp(double value)
    {
        if (value <= 0 || double.IsNaN(value) || double.IsInfinity(value))
        {
            return null;
        }

        try
        {
            var milliseconds = value < 10_000_000_000 ? value * 1000 : value;
            return DateTimeOffset.FromUnixTimeMilliseconds((long)milliseconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static TimeSpan PositiveDuration(TimeSpan value, TimeSpan fallback)
    {
        return value > TimeSpan.Zero ? value : fallback;
    }

    private static string GetRateLimitPartitionKey(HttpContext context)
    {
        var forwardedFor = context.Request.Headers["X-Forwarded-For"].ToString();
        if (!string.IsNullOrWhiteSpace(forwardedFor))
        {
            var forwardedClient = forwardedFor.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(forwardedClient))
            {
                return forwardedClient;
            }
        }

        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    /// <summary>
    /// Compresses <paramref name="input"/> bytes using gzip (Optimal level).
    /// Uses <see cref="RecyclableMemoryStreamManager"/> to pool the intermediate buffer.
    /// </summary>
    private static byte[] CompressGzip(byte[] input, RecyclableMemoryStreamManager mgr)
    {
        using var output = mgr.GetStream("gzip-compress");
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            if (MemoryMarshal.TryGetArray<byte>(input, out var seg))
            {
                gzip.Write(seg.Array!, seg.Offset, seg.Count);
            }
            else
            {
                gzip.Write(input, 0, input.Length);
            }
        }
        return output.ToArray();
    }
}

