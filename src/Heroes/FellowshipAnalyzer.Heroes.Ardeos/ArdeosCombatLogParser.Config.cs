using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.FellowshipLogs;

namespace FellowshipAnalyzer.Heroes.Ardeos.Analysis;

public sealed partial class ArdeosCombatLogParser
{
    public static HeroConfig HeroConfig { get; } = new()
    {
        Support = SupportLevel.Minimal,
        Maintainers = [Contributors.Seriousnes],
        Season = Season.HalloweenReset,
        Changelog = Changelog.Entries,
        ExampleReport = "a:dXGv74VgMy9T1xLD/53/145",
    };
}
