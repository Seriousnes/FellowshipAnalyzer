using System.Text.Json;

using FellowshipAnalyzer.Api.GraphQL;
using FellowshipAnalyzer.Core.FellowshipLogs;

using Microsoft.IO;

using StrawberryShake;

namespace FellowshipAnalyzer.Api.Core;

internal sealed record RawEventsResult(byte[] JsonBytes, bool InProgress, bool HasEvents);

internal sealed record UsageFacts(string? Hero, string? Dungeon);

public sealed class FellowshipLogsService(IFellowshipLogsApiClient client, RecyclableMemoryStreamManager streamManager)
{
    internal async Task<RawEventsResult> GetRawEventsAsync(
        string reportCode, int playerId, int dungeonId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reportCode))
            throw new ArgumentException("Report code is required.", nameof(reportCode));
        if (playerId <= 0)
            throw new ArgumentOutOfRangeException(nameof(playerId), "Player ID must be greater than zero.");
        if (dungeonId <= 0)
            throw new ArgumentOutOfRangeException(nameof(dungeonId), "Dungeon ID must be greater than zero.");

        using var stream = streamManager.GetStream("fellowship-events");
        using var writer = new Utf8JsonWriter((Stream)stream);

        var first = await GetEventsPageAsync(
            reportCode, dungeonId, playerId, includeDungeon: true, startTime: 0, endTime: 0, cancellationToken);
        var dungeon = first.Fights?.FirstOrDefault(f => f is not null);
        var inProgress = dungeon?.InProgress ?? false;

        writer.WriteStartObject();
        writer.WriteBoolean("inProgress", inProgress);
        writer.WritePropertyName("events");
        writer.WriteStartArray();

        var page = first.Events;
        var pageStartTime = 0d;
        var eventCount = 0;
        while (true)
        {
            eventCount += WriteEvents(writer, page?.Data);
            writer.Flush();

            if (NextPageStartTime(page?.NextPageTimestamp, pageStartTime) is not { } nextStartTime)
                break;

            var next = await GetEventsPageAsync(
                reportCode, dungeonId, playerId, includeDungeon: false, startTime: nextStartTime, endTime: DungeonEndTime(dungeon?.EndTime), cancellationToken);
            page = next.Events;
            pageStartTime = nextStartTime;
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();

        return new RawEventsResult(stream.ToArray(), inProgress, eventCount > 0);
    }

    /// <summary>
    /// Fetches all death events for a dungeon regardless of who dealt the killing blow or which side died.
    /// The Fellowship Logs <c>events(dataType: Deaths)</c> stream is split by <c>hostilityType</c>:
    /// the enemy view returns enemy deaths, the friendly view returns player deaths. Neither value
    /// returns both, so both are fetched and concatenated into a single <c>events</c> array. This is
    /// dungeon-scoped (no player filter), so it is shared by every combatant in the dungeon.
    /// </summary>
    internal async Task<RawEventsResult> GetRawDeathsAsync(
        string reportCode, int dungeonId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reportCode))
            throw new ArgumentException("Report code is required.", nameof(reportCode));
        if (dungeonId <= 0)
            throw new ArgumentOutOfRangeException(nameof(dungeonId), "Dungeon ID must be greater than zero.");

        var enemyDeaths = new List<JsonElement>();
        var friendlyDeaths = new List<JsonElement>();

        var first = await GetDeathsPageAsync(
            reportCode, dungeonId, includeDungeon: true, enemyDeathsStartTime: 0, friendlyDeathsStartTime: 0, endTime: 0, cancellationToken);
        var dungeon = first.Fights?.FirstOrDefault(f => f is not null);
        var inProgress = dungeon?.InProgress ?? false;

        AddEvents(enemyDeaths, first.EnemyDeaths?.Data);
        AddEvents(friendlyDeaths, first.FriendlyDeaths?.Data);
        var enemyStartTime = NextPageStartTime(first.EnemyDeaths?.NextPageTimestamp, 0);
        var friendlyStartTime = NextPageStartTime(first.FriendlyDeaths?.NextPageTimestamp, 0);

        while (enemyStartTime is not null || friendlyStartTime is not null)
        {
            var next = await GetDeathsPageAsync(
                reportCode, dungeonId, false, enemyStartTime, friendlyStartTime, DungeonEndTime(dungeon?.EndTime), cancellationToken);

            if (enemyStartTime is { } enemyStart)
            {
                AddEvents(enemyDeaths, next.EnemyDeaths?.Data);
                enemyStartTime = NextPageStartTime(next.EnemyDeaths?.NextPageTimestamp, enemyStart);
            }
            if (friendlyStartTime is { } friendlyStart)
            {
                AddEvents(friendlyDeaths, next.FriendlyDeaths?.Data);
                friendlyStartTime = NextPageStartTime(next.FriendlyDeaths?.NextPageTimestamp, friendlyStart);
            }
        }

        using var stream = streamManager.GetStream("fellowship-deaths");
        using (var writer = new Utf8JsonWriter((Stream)stream))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("inProgress", inProgress);
            writer.WritePropertyName("events");
            writer.WriteStartArray();
            foreach (var death in enemyDeaths.Concat(friendlyDeaths))
            {
                death.WriteTo(writer);
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return new RawEventsResult(stream.ToArray(), inProgress, enemyDeaths.Count + friendlyDeaths.Count > 0);

        static void AddEvents(List<JsonElement> events, JsonElement? data)
        {
            foreach (var element in EnumerateEvents(data))
            {
                events.Add(element.Clone());
            }
        }
    }

    private async Task<IGetEvents_ReportData_Report> GetEventsPageAsync(
        string reportCode, int dungeonId, int playerId, bool includeDungeon, double startTime, double endTime,
        CancellationToken cancellationToken)
    {
        var result = await client.GetEvents.ExecuteAsync(
            code: reportCode,
            fightIDs: [dungeonId],
            sourceID: playerId,
            includeDungeon: includeDungeon,
            startTime: startTime,
            endTime: endTime,
            cancellationToken: cancellationToken);
        ThrowIfErrors(result);

        return result.Data!.ReportData?.Report
            ?? throw new InvalidOperationException("GraphQL response did not contain expected event data.");
    }

    private async Task<IGetDeaths_ReportData_Report> GetDeathsPageAsync(
        string reportCode, int dungeonId, bool includeDungeon, double? enemyDeathsStartTime, double? friendlyDeathsStartTime, double endTime,
        CancellationToken cancellationToken)
    {
        var result = await client.GetDeaths.ExecuteAsync(
            code: reportCode,
            fightIDs: [dungeonId],
            includeDungeon: includeDungeon,
            includeEnemyDeaths: enemyDeathsStartTime is not null,
            enemyDeathsStartTime: enemyDeathsStartTime ?? 0,
            includeFriendlyDeaths: friendlyDeathsStartTime is not null,
            friendlyDeathsStartTime: friendlyDeathsStartTime ?? 0,
            endTime: endTime,
            cancellationToken: cancellationToken);
        ThrowIfErrors(result);

        return result.Data!.ReportData?.Report
            ?? throw new InvalidOperationException("GraphQL response did not contain expected death data.");
    }

    /// <summary>
    /// Start time of the page after one that began at <paramref name="pageStartTime"/>, or <c>null</c>
    /// on the last page. Throws when the upstream <c>nextPageTimestamp</c> does not advance past the page's start.
    /// </summary>
    private static double? NextPageStartTime(double? nextPageTimestamp, double pageStartTime)
    {
        if (nextPageTimestamp is { } next && next <= pageStartTime)
            throw new InvalidOperationException(
                $"Event page starting at {pageStartTime} returned nextPageTimestamp {next}, which does not advance the stream.");

        return nextPageTimestamp;
    }

    /// <summary>
    /// End time for follow-up pages. The upstream answers a page with a start time and no end time
    /// as an empty last page.
    /// </summary>
    private static double DungeonEndTime(double? dungeonEndTime) =>
        dungeonEndTime
            ?? throw new InvalidOperationException("Event stream has a next page, but the response did not contain the dungeon's end time.");

    private static int WriteEvents(Utf8JsonWriter writer, JsonElement? data)
    {
        var count = 0;
        foreach (var element in EnumerateEvents(data))
        {
            element.WriteTo(writer);
            count++;
        }
        return count;
    }

    private static IEnumerable<JsonElement> EnumerateEvents(JsonElement? data) => data switch
    {
        null => [],
        { ValueKind: JsonValueKind.Array } array => array.EnumerateArray(),
        { } other => throw new InvalidOperationException($"Unexpected JSON kind for events data: {other.ValueKind}."),
    };

    internal async Task<UsageFacts> GetUsageFactsAsync(
        string reportCode, int playerId, int dungeonId,
        CancellationToken cancellationToken = default)
    {
        var result = await client.GetUsageFacts.ExecuteAsync(
            reportCode, [dungeonId], cancellationToken);
        ThrowIfErrors(result);

        var report = result.Data!.ReportData?.Report;

        var dungeon = report?.Fights?.FirstOrDefault(fight => fight is not null)?.Name;
        var hero = report?.MasterData?.Actors?
            .FirstOrDefault(actor => actor?.Id == playerId)?.SubType;

        return new UsageFacts(hero, dungeon);
    }

    public async Task<AnalysisPreload> GetReportMasterDataAsync(
        string reportCode, int? dungeonId = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reportCode))
            throw new ArgumentException("Report code is required.", nameof(reportCode));

        int?[] dungeonIds = dungeonId is { } id ? [id] : [];
        var result = await client.GetReportMasterData.ExecuteAsync(
            reportCode, dungeonIds, dungeonId is not null, cancellationToken);
        ThrowIfErrors(result);

        var report = result.Data!.ReportData?.Report
            ?? throw new InvalidOperationException("GraphQL response did not contain expected analysis preload data.");

        return report.MapAnalysisPreload(reportCode);
    }

    public async Task<CharacterReports> GetCharacterReportsAsync(
        int characterId,
        CancellationToken cancellationToken = default)
    {
        if (characterId <= 0)
            throw new ArgumentOutOfRangeException(nameof(characterId), "Character ID must be greater than zero.");

        var result = await client.GetCharacterReports.ExecuteAsync(characterId, cancellationToken);
        ThrowIfErrors(result);

        var character = result.Data!.CharacterData?.Character
            ?? throw new InvalidOperationException("GraphQL response did not contain expected character data.");

        return character.MapCharacterReports();
    }

    public async Task<SeasonList> GetSeasonsAsync(CancellationToken cancellationToken = default)
    {
        var result = await client.GetSeasons.ExecuteAsync(cancellationToken);
        ThrowIfErrors(result);

        var zones = result.Data!.WorldData?.Zones
            ?? throw new InvalidOperationException("GraphQL response did not contain expected zone data.");

        return zones.MapSeasons();
    }

    private static void ThrowIfErrors<T>(IOperationResult<T> result) where T : class
    {
        if (result.Errors is { Count: > 0 })
        {
            var messages = string.Join("; ", result.Errors.Select(e => e.Message));
            throw new InvalidOperationException($"GraphQL errors: {messages}");
        }
        if (result.Data is null)
            throw new InvalidOperationException("GraphQL response contained no data.");
    }
}
