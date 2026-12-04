using FellowshipAnalyzer.Core.Analysis;

namespace FellowshipAnalyzer.Core.UI.Guides;

/// <summary>
/// The <see cref="InterruptGuide"/> rating for interrupt casts that interrupted a spell, out of
/// interrupt casts. One set of tiers serves every hero.
/// </summary>
public static class InterruptTiers
{
    /// <summary>Interrupt casts a pull needs before its row has a tier.</summary>
    public const int MinimumPullCasts = 3;

    /// <summary>Percent of interrupt casts a share must be strictly above for <see cref="QualitativePerformance.Perfect"/>.</summary>
    public const int PerfectAbovePercent = 95;

    /// <summary>Percent of interrupt casts a share must reach for <see cref="QualitativePerformance.Good"/>.</summary>
    public const int GoodPercent = 90;

    /// <summary>Percent of interrupt casts a share must reach for <see cref="QualitativePerformance.Ok"/>.</summary>
    public const int OkPercent = 75;

    /// <summary>
    /// <see cref="QualitativePerformance.Perfect"/> above 95%, <see cref="QualitativePerformance.Good"/>
    /// at 90%, <see cref="QualitativePerformance.Ok"/> at 75%, otherwise
    /// <see cref="QualitativePerformance.Fail"/>; <c>null</c> with no interrupt cast.
    /// </summary>
    /// <param name="interrupted">Interrupt casts that interrupted a spell.</param>
    /// <param name="casts">Interrupt casts.</param>
    public static QualitativePerformance? For(int interrupted, int casts)
    {
        if (casts <= 0) return null;

        var percentTimesCasts = interrupted * 100;
        return percentTimesCasts > PerfectAbovePercent * casts ? QualitativePerformance.Perfect
            : percentTimesCasts >= GoodPercent * casts ? QualitativePerformance.Good
            : percentTimesCasts >= OkPercent * casts ? QualitativePerformance.Ok
            : QualitativePerformance.Fail;
    }

    /// <summary>The tier for one pull's row: <see cref="For"/>, or <c>null</c> below <see cref="MinimumPullCasts"/> interrupt casts.</summary>
    /// <param name="interrupted">Interrupt casts in the pull that interrupted a spell.</param>
    /// <param name="casts">Interrupt casts in the pull.</param>
    public static QualitativePerformance? ForPull(int interrupted, int casts) =>
        casts < MinimumPullCasts ? null : For(interrupted, casts);
}
