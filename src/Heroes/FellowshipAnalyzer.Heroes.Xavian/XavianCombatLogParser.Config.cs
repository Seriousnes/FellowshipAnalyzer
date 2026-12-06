using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.FellowshipLogs;

namespace FellowshipAnalyzer.Heroes.Xavian.Analysis;

public sealed partial class XavianCombatLogParser
{
    public static HeroConfig HeroConfig { get; } = new()
    {
        Support = SupportLevel.Minimal,
        Maintainers = [Contributors.Seriousnes],
        Season = Season.HalloweenReset,
        Changelog = Changelog.Entries,
        ExampleReport = "a:2CL3gJ6VdjRtfa41/32/136",
    };
}
