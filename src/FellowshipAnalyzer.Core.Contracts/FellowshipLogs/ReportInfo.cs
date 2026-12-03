using System.Text.Json.Serialization;

namespace FellowshipAnalyzer.Core.FellowshipLogs;

/// <summary>
/// Metadata about a combat log report: title, timing, dungeons, and actors.
/// </summary>
public sealed record ReportInfo(
    string Code,
    string? Title,
    double StartTime,
    double? EndTime,
    List<ReportDungeon> Dungeons,
    List<ReportActor> Actors,
    SeasonList? Seasons = null
)
{
    private const string PlayerActorType = "Player";

    private const string NoSeasonsMessage =
        "Fellowship Logs returned no seasons, so the season of this report's dungeons is unknown. Reload the page to try again.";

    private const string NoCurrentSeasonMessage =
        "Fellowship Logs has no current season, so no dungeon can be loaded.";

    /// <summary>
    /// The current season. Throws <see cref="InvalidOperationException"/> when the report has no seasons or
    /// Fellowship Logs has no current season, because no dungeon can then be verified.
    /// </summary>
    [JsonIgnore]
    public Season CurrentSeason =>
        Seasons is null
            ? throw new InvalidOperationException(NoSeasonsMessage)
            : Seasons.Current ?? throw new InvalidOperationException(NoCurrentSeasonMessage);

    /// <summary>The report's dungeons from the current season.</summary>
    public List<ReportDungeon> CurrentSeasonDungeons()
    {
        var current = CurrentSeason;
        return [.. Dungeons.Where(current.Has)];
    }

    public DungeonSeason SeasonOf(ReportDungeon dungeon)
    {
        var current = CurrentSeason;
        return new DungeonSeason(dungeon, Seasons!.Of(dungeon), current);
    }

    /// <summary>
    /// Throws <see cref="DungeonSeasonException"/> when <paramref name="dungeon"/> is from another season
    /// or from no season.
    /// </summary>
    public void RequireCurrentSeason(ReportDungeon dungeon)
    {
        var season = SeasonOf(dungeon);
        if (!season.IsCurrent)
            throw new DungeonSeasonException(season);
    }

    /// <summary>
    /// Icon URL of the first non-player actor named <paramref name="name"/> that has an icon, or
    /// <see langword="null"/> when there is none. Names are matched case-insensitively; a boss and the
    /// dungeon it headlines share a name. Reports may contain unnamed actors, so a
    /// <see langword="null"/> or empty <paramref name="name"/> never matches.
    /// </summary>
    public string? FindNpcIconUrl(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return null;

        foreach (var actor in Actors)
        {
            if (string.Equals(actor.Type, PlayerActorType, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.Equals(actor.Name, name, StringComparison.OrdinalIgnoreCase))
                continue;

            if (actor.IconUrl is { } iconUrl)
                return iconUrl;
        }

        return null;
    }
}
