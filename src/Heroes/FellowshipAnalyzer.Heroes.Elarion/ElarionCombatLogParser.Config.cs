using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.FellowshipLogs;

namespace FellowshipAnalyzer.Heroes.Elarion.Analysis;

public sealed partial class ElarionCombatLogParser
{
    public static HeroConfig HeroConfig { get; } = new()
    {
        Support = SupportLevel.Minimal,
        Maintainers = [Contributors.Seriousnes],
        Season = Season.HalloweenReset,
        Changelog = Changelog.Entries,
        ExampleReport = "a:V2XvpaMWxLTnjDAZ/43/2",
    };
}
