using FellowshipAnalyzer.Core.Game;

namespace FellowshipAnalyzer.Core.Analysis;

/// <summary>
/// The Mystic blessing: the player's POWER abilities gain power for the Spirit the player has, up to a Spirit
/// threshold. The power for each step of Spirit, the step and the threshold are the blessing's
/// <see cref="GlyphTuning.TheMystic"/> rows, by tier. The blessing has no event in the log.
/// </summary>
public static class TheMystic
{
    /// <summary>The blessing's name, which identifies it across the gear slots it can be slotted into.</summary>
    public const string Blessing = "The Mystic";

    /// <summary>
    /// The power the blessing gives a POWER ability of <paramref name="combatant"/> at <paramref name="spirit"/>,
    /// both as fractions (0.04 = 4%), or 0 when the player has no tier of it.
    /// </summary>
    public static double PowerAt(FullCombatant combatant, double spirit)
    {
        var tier = combatant.BlessingLevel(Blessing);
        if (tier <= 0) return 0.0;

        var countedSpirit = Math.Min(Math.Max(spirit, 0.0), ByTier(GlyphTuning.TheMystic.SpiritThreshold, tier));
        return countedSpirit
            * ByTier(GlyphTuning.TheMystic.PowerValuesPerSpiritAmountInPercentage, tier)
            / ByTier(GlyphTuning.TheMystic.SpiritAmountPerPowerInPercentage, tier);
    }

    private static double ByTier(ReadOnlySpan<double> values, int tier) => values[Math.Min(tier, values.Length) - 1];
}
