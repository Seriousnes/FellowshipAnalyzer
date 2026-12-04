namespace FellowshipAnalyzer.Core.FellowshipLogs;

/// <summary>
/// The season of one dungeon next to the current season.
/// </summary>
/// <param name="Season">The dungeon's season, or <see langword="null"/> when no season has its encounter.</param>
public sealed record DungeonSeason(ReportDungeon Dungeon, Season? Season, Season Current)
{
    public bool IsCurrent => Season?.Id == Current.Id;
}
