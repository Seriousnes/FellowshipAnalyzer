using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.FellowshipLogs;

namespace FellowshipAnalyzer.Heroes.Xavian.Analysis;

public sealed partial class XavianCombatLogParser
{
    public static HeroConfig HeroConfig { get; } = new()
    {
        Support = SupportLevel.Minimal,
        Maintainers = [Contributors.Seriousnes],
        Season = Season.WinterReset,
        Changelog = Changelog.Entries,
        ExampleReport = "JwTgytkjcd3YmxWH/34/41",
    };
}
