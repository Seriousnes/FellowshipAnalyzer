using FellowshipAnalyzer.Core.Analysis;

namespace FellowshipAnalyzer.Core.FellowshipLogs;

/// <summary>
/// A dungeon next to the season a hero's analysis supports.
/// </summary>
/// <param name="Supported">The season <paramref name="Hero"/>'s analysis supports.</param>
public sealed record DungeonSeason(ReportDungeon Dungeon, HeroName Hero, Season Supported);
