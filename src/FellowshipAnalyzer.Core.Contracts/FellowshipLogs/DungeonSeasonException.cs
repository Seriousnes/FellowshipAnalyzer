namespace FellowshipAnalyzer.Core.FellowshipLogs;

/// <summary>
/// Thrown for a dungeon from a season other than the current one. Such a dungeon is not analyzed.
/// </summary>
public sealed class DungeonSeasonException(DungeonSeason season)
    : Exception($"{season.Dungeon.Name} is not from {season.Current.Name}.")
{
    public DungeonSeason Season { get; } = season;
}
