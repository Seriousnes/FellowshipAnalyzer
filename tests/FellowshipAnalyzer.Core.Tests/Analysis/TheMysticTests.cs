using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Core.Game;

using Xunit;

namespace FellowshipAnalyzer.Core.Tests.Analysis;

public sealed class TheMysticTests
{
    private const int BlessingId = 4_000_190;
    private const int FirstItemId = 1;
    private const int Precision = 12;
    private const double Spirit = 0.24;

    [Fact]
    public void WithoutTheBlessing_PowerIsZero() =>
        Assert.Equal(0.0, TheMystic.PowerAt(Combatant(), Spirit));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void OneCopy_GivesItsLevelsPowerForEachStepOfSpirit(int level)
    {
        var expected = Spirit
            * GlyphTuning.TheMystic.PowerValuesPerSpiritAmountInPercentage[level - 1]
            / GlyphTuning.TheMystic.SpiritAmountPerPowerInPercentage[level - 1];

        Assert.True(expected > 0.0);
        Assert.Equal(expected, TheMystic.PowerAt(Combatant(level), Spirit), Precision);
    }

    [Fact]
    public void Copies_SumTheirLevels()
    {
        Assert.Equal(TheMystic.PowerAt(Combatant(2), Spirit), TheMystic.PowerAt(Combatant(1, 1), Spirit), Precision);
        Assert.Equal(TheMystic.PowerAt(Combatant(4), Spirit), TheMystic.PowerAt(Combatant(1, 1, 2), Spirit), Precision);
        Assert.True(TheMystic.PowerAt(Combatant(1, 1), Spirit) > TheMystic.PowerAt(Combatant(1), Spirit));
    }

    [Fact]
    public void LevelsPastTheHighestTier_GiveTheHighestTiersPower()
    {
        var highestTier = GlyphTuning.TheMystic.PowerValuesPerSpiritAmountInPercentage.Length;

        Assert.Equal(
            TheMystic.PowerAt(Combatant(highestTier), Spirit),
            TheMystic.PowerAt(Combatant(highestTier, highestTier), Spirit),
            Precision);
    }

    [Fact]
    public void SpiritPastTheThreshold_AddsNoPower()
    {
        var threshold = GlyphTuning.TheMystic.SpiritThreshold[0];
        var atThreshold = TheMystic.PowerAt(Combatant(1), threshold);

        Assert.True(atThreshold > TheMystic.PowerAt(Combatant(1), threshold / 2));
        Assert.Equal(atThreshold, TheMystic.PowerAt(Combatant(1), threshold * 2), Precision);
    }

    private static FullCombatant Combatant(params int[] levels) => new(new CombatantInfoEvent
    {
        Gear =
        [
            .. levels.Select((level, index) => new Item
            {
                Id = FirstItemId + index,
                Blessings = [new ItemBlessing { Id = BlessingId, Level = level, Name = TheMystic.Blessing }],
            }),
        ],
    });
}
