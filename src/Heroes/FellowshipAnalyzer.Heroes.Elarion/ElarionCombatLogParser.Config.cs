using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.FellowshipLogs;

namespace FellowshipAnalyzer.Heroes.Elarion.Analysis;

public sealed partial class ElarionCombatLogParser
{
    public static HeroConfig HeroConfig { get; } = new()
    {
        Support = SupportLevel.Minimal,
        Maintainers = [Contributors.Seriousnes],
        Season = Season.WinterReset,
        Changelog = Changelog.Entries,
        ExampleReport = "2Fbw4JtZLcQzGyAP/14/105",
    };
}
