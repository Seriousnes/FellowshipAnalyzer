using System.ComponentModel;

namespace FellowshipAnalyzer.Core.FellowshipLogs;

public enum Season
{
    [Description("Early Access Season 1")]
    EarlyAccessSeason1 = 1,
    [Description("Early Access Season 2")]
    EarlyAccessSeason2 = 2,
    [Description("Early Access Season 3")]
    EarlyAccessSeason3 = 3,
    [Description("Halloween Reset")]
    HalloweenReset = 4,
    [Description("Winter Reset")]
    WinterReset = 5,
}
