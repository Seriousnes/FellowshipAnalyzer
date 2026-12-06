using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.FellowshipLogs;

namespace FellowshipAnalyzer.Heroes.Meiko.Analysis;

public sealed partial class MeikoCombatLogParser
{
    public static HeroConfig HeroConfig { get; } = new()
    {
        Support = SupportLevel.Minimal,
        Maintainers = [Contributors.Seriousnes],
        Season = Season.HalloweenReset,
        Changelog = Changelog.Entries,
        ExampleReport = "a:dXGv74VgMy9T1xLD/53/4",
    };
}
