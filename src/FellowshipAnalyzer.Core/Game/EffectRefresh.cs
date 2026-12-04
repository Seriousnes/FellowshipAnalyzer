namespace FellowshipAnalyzer.Core.Common;

/// <summary>
/// Game settings for an effect refresh.
/// </summary>
public static class EffectRefresh
{
    /// <summary>
    /// The share of an effect's duration a refresh keeps from the time left, for an effect with the
    /// <c>EffectLogic.CarryOverDuration</c> tag. A refresh of such an effect lasts its duration plus the
    /// time left, up to this share of the duration. The game setting is
    /// <c>GameplayEffectRefreshDurationCarryOverLimit</c>.
    /// </summary>
    public const double DurationCarryOverLimit = 0.3;
}
