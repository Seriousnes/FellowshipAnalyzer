using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.FellowshipLogs;

namespace FellowshipAnalyzer.Heroes.Sylvie.Analysis;

public sealed partial class SylvieCombatLogParser
{
    public static HeroConfig HeroConfig { get; } = new()
    {
        Support = SupportLevel.Minimal,
        Maintainers = [Contributors.Seriousnes],
        Season = Season.WinterReset,
        Changelog = Changelog.Entries,
        ExampleReport = "Z1KpFzgALDNTjrGx/17/4",
    };
}
