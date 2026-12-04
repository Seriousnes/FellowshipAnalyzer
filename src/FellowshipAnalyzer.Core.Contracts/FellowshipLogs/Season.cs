namespace FellowshipAnalyzer.Core.FellowshipLogs;

/// <summary>
/// A Fellowship Logs zone: one season of the game and the encounters ranked in it.
/// </summary>
/// <param name="Frozen">True once Fellowship Logs has closed the season's rankings.</param>
/// <param name="EncounterIds">The <see cref="ReportDungeon.EncounterId"/> values of the season's dungeons.</param>
public sealed record Season(int Id, string Name, bool Frozen, List<int> EncounterIds)
{
    public bool Has(ReportDungeon dungeon) => EncounterIds.Contains(dungeon.EncounterId);
}
