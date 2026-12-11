using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.FellowshipLogs;

namespace FellowshipAnalyzer.Heroes.Aeona.Analysis;

public sealed partial class AeonaCombatLogParser
{
    public static HeroConfig HeroConfig { get; } = new()
    {
        Support = SupportLevel.Minimal,
        Maintainers = [Contributors.Seriousnes],
        Season = Season.WinterReset,
        Changelog = Changelog.Entries,
        ExampleReport = "7rp2NA3damkcZHQq/22/4",
    };
}
