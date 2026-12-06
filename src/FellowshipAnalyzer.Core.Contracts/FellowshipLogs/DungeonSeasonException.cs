namespace FellowshipAnalyzer.Core.FellowshipLogs;

/// <summary>
/// Thrown for a dungeon outside the season a hero's analysis supports. Such a dungeon is not analyzed for that
/// hero.
/// </summary>
public sealed class DungeonSeasonException(DungeonSeason season)
    : Exception($"{season.Dungeon.Name} is not from {season.Supported.GetDescription()}.")
{
    public DungeonSeason Season { get; } = season;
}
