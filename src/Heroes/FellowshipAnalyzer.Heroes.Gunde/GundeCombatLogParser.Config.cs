using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.FellowshipLogs;

namespace FellowshipAnalyzer.Heroes.Gunde.Analysis;

public sealed partial class GundeCombatLogParser
{
    public static HeroConfig HeroConfig { get; } = new()
    {
        Support = SupportLevel.Minimal,
        Maintainers = [Contributors.Seriousnes],
        Season = Season.WinterReset,
        Changelog = Changelog.Entries,
        ExampleReport = "6MzG2Ffjq1Hb7ZcL/4/3",
    };
}
