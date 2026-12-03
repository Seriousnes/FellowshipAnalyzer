using System.Text.Json.Serialization;

namespace FellowshipAnalyzer.Core.FellowshipLogs;

/// <summary>
/// Every season Fellowship Logs lists.
/// </summary>
public sealed record SeasonList(List<Season> All)
{
    /// <summary>
    /// The season whose rankings are open, or <see langword="null"/> when every season is frozen.
    /// With several open seasons it is the one with the highest id.
    /// </summary>
    [JsonIgnore]
    public Season? Current => All.Where(season => !season.Frozen).MaxBy(season => season.Id);

    /// <summary>
    /// The season <paramref name="dungeon"/> belongs to: the current season when it has the dungeon's
    /// encounter, otherwise the latest other season with it, otherwise <see langword="null"/>.
    /// </summary>
    public Season? Of(ReportDungeon dungeon) =>
        Current is { } current && current.Has(dungeon)
            ? current
            : All.Where(season => season.Has(dungeon)).MaxBy(season => season.Id);
}
