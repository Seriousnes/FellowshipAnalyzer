using System.Text.Json.Serialization;

using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Game;

namespace FellowshipAnalyzer.Core.FellowshipLogs;

/// <summary>
/// Represents a single dungeon run within a report.
/// </summary>
/// <param name="Modifiers">
/// The ids of the dungeon modifiers the run was played with, matching the codex <c>modifier</c> records,
/// or <c>null</c> when the report does not say.
/// </param>
public sealed record ReportDungeon(
    int Id,
    string Name,
    int EncounterId,
    bool? Kill,
    double StartTime,
    double EndTime,
    int? Difficulty,
    List<int>? FriendlyPlayers,
    double? CompletionPercentage,
    bool InProgress = false,
    List<DungeonPull>? DungeonPulls = null,
    List<DungeonNpc>? EnemyNpcs = null,
    List<int>? Modifiers = null
)
{
    private const int ZoneEncounterOffset = 100_000;

    /// <summary>The season whose dungeons include <see cref="EncounterId"/>, or <see langword="null"/> when no season does.</summary>
    [JsonIgnore]
    public Season? Season => SeasonEncounters.Of(EncounterId);

    /// <summary>
    /// Throws <see cref="DungeonSeasonException"/> when the dungeon is from a season other than
    /// <paramref name="supported"/>, the season <paramref name="hero"/>'s analysis supports, or from no season.
    /// </summary>
    public void RequireSeason(HeroName hero, Season supported)
    {
        if (Season != supported)
            throw new DungeonSeasonException(new DungeonSeason(this, hero, supported));
    }

    /// <summary>
    /// Icon URL for the dungeon/zone this dungeon took place in, served from the Fellowship Codex, or
    /// <see langword="null"/> when the dungeon has no zone. Some reports offset the zone id by 
    /// <c>100000</c>, so <see cref="EncounterId"/> is reduced modulo that offset before use.
    /// </summary>
    public string? DungeonIconUrl =>
        EncounterId % ZoneEncounterOffset is int zoneId and > 0
        && CodexTextureAddresses.DungeonIconFor(zoneId) is { } texture
            ? CodexTextureAddresses.IconUrl(texture)
            : null;
}