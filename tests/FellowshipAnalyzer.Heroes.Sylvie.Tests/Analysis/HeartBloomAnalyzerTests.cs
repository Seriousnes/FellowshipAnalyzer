using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Analysis.Gems;
using FellowshipAnalyzer.Core.Common.Spells.Sylvie;
using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Core.Game;
using FellowshipAnalyzer.Heroes.Sylvie.Modules;

using Shouldly;

using Xunit;

using Items = FellowshipAnalyzer.Core.Common.Items.Items;
using Spells = FellowshipAnalyzer.Core.Common.Spells.Sylvie.Spells;
using SylvieTalents = FellowshipAnalyzer.Core.Common.Spells.SylvieTalents;

using static FellowshipAnalyzer.Heroes.Sylvie.Tests.Analysis.SylvieAnalysisFixture;

namespace FellowshipAnalyzer.Heroes.Sylvie.Tests.Analysis;

public sealed class HeartBloomAnalyzerTests
{
    private const int CastAt = PullStart + 1_000;
    private const int ObservedIntervalMs = 2_004;
    private const double ScalePrecision = 1e-9;

    [Fact]
    public async Task OnlyFlutterflyHealingWhileTheBloomIsAliveIsStored()
    {
        var parser = await Analyze(
            Heal(CastAt - 500, Spells.FluttercallHealHot, TankId, amount: 5_000),
            Cast(CastAt, Spells.HeartBloom),
            Heal(CastAt + 1_000, Spells.FluttercallHealHot, TankId, amount: 400, overheal: 600),
            Heal(CastAt + SylvieKit.HeartBloomDurationMs, Spells.FluttercallHealHot, AllyId, amount: 200, overheal: 800),
            Heal(CastAt + SylvieKit.HeartBloomDurationMs + 1, Spells.FluttercallHealHot, AllyId, amount: 7_000));

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();

        bloom.FlutterflyEffective.ShouldBe(600);
        bloom.FlutterflyOverheal.ShouldBe(1_400);
        bloom.FlutterflyFed.ShouldBe(2_000);
    }

    [Fact]
    public async Task EveryFlutterflyHealingSpellIsStoredWithItsOverheal()
    {
        var parser = await Analyze(
            Cast(PullStart + 1_000, Spells.HeartBloom),
            Heal(PullStart + 2_000, Spells.FluttercallHealHot, TankId, amount: 100, overheal: 10),
            Heal(PullStart + 3_000, Spells.FluttercallRestoreLife, TankId, amount: 200, overheal: 20),
            Heal(PullStart + 4_000, Spells.FluttercallRestoreLifeHot, AllyId, amount: 300, overheal: 30),
            Heal(PullStart + 5_000, Spells.LifePetal, AllyId, amount: 9_000),
            Heal(PullStart + 6_000, Spells.Nettlebolt, TankId, amount: 9_000));

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();

        bloom.FlutterflyEffective.ShouldBe(600);
        bloom.FlutterflyOverheal.ShouldBe(60);
        bloom.FlutterflyFed.ShouldBe(660);
    }

    [Fact]
    public async Task WithoutFlowerPowerABloomStoresTheBaseShare()
    {
        var parser = await Analyze(
            Cast(PullStart + 1_000, Spells.HeartBloom),
            Heal(PullStart + 2_000, Spells.FluttercallHealHot, TankId, amount: 7_000, overheal: 3_000));

        var analyzer = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer;
        var bloom = analyzer.Casts.ShouldHaveSingleItem();

        analyzer.StoredShare.ShouldBe(SpellTuning.HeartBloom.AccumulatedHealScalar);
        bloom.StoredShare.ShouldBe(SpellTuning.HeartBloom.AccumulatedHealScalar);
        bloom.Stored.ShouldBe((long)Math.Round(10_000 * SpellTuning.HeartBloom.AccumulatedHealScalar));
        analyzer.TotalStored.ShouldBe(bloom.Stored);
    }

    [Fact]
    public async Task WithFlowerPowerABloomStoresTheTalentShare()
    {
        var parser = await Analyze(
            Combatant(SylvieTalents.FlowerPower),
            Cast(PullStart + 1_000, Spells.HeartBloom),
            Heal(PullStart + 2_000, Spells.FluttercallHealHot, TankId, amount: 7_000, overheal: 3_000));

        var analyzer = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer;
        var bloom = analyzer.Casts.ShouldHaveSingleItem();

        analyzer.StoredShare.ShouldBe(TalentTuning.FlowerPower.Charges_AccumulatedHealScaler);
        bloom.Stored.ShouldBe((long)Math.Round(10_000 * TalentTuning.FlowerPower.Charges_AccumulatedHealScaler));
    }

    [Fact]
    public async Task TwoBloomsAliveAtOnceEachStoreTheSameHeal()
    {
        var parser = await Analyze(
            Combatant(SylvieTalents.FlowerPower),
            Cast(PullStart + 1_000, Spells.HeartBloom),
            Heal(PullStart + 2_000, Spells.FluttercallHealHot, TankId, amount: 300),
            Cast(PullStart + 3_000, Spells.HeartBloom),
            Heal(PullStart + 4_000, Spells.FluttercallRestoreLife, TankId, amount: 500, overheal: 100));

        var casts = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts;

        casts.Count.ShouldBe(2);
        casts[0].FlutterflyFed.ShouldBe(900);
        casts[1].FlutterflyFed.ShouldBe(600);
    }

    [Fact]
    public async Task ReleasesAreCountedByTheirTwoSecondInterval()
    {
        var parser = await Analyze(
            Cast(PullStart + 1_000, Spells.HeartBloom),
            Heal(PullStart + 1_500, Spells.FluttercallHealHot, TankId, amount: 1_000),
            Heal(PullStart + 3_000, Spells.HeartBloom, TankId, amount: 100),
            Heal(PullStart + 3_001, Spells.HeartBloom, AllyId, amount: 100),
            Heal(PullStart + 5_000, Spells.HeartBloom, TankId, amount: 100),
            Heal(PullStart + 7_000, Spells.HeartBloom, TankId, amount: 100));

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();

        bloom.Releases.Count.ShouldBe(3);
        bloom.ReleasedInFull.ShouldBeFalse();
        SylvieKit.HeartBloomReleases.ShouldBe(8);
    }

    [Fact]
    public async Task UnderSpiritOfHeroismACastExpectsEightReleasesTwoSecondsApart()
    {
        var parser = await Analyze(
            [
                ApplyBuff(PullStart + 500, Core.Common.Spells.Spells.SpiritOfHeroism, PlayerId),
                Cast(CastAt, Spells.HeartBloom),
                Heal(CastAt + 500, Spells.FluttercallHealHot, TankId, amount: 1_000),
                .. Enumerable.Range(1, 8).SelectMany(index => new[]
                {
                    Heal(CastAt + (index * ObservedIntervalMs), Spells.HeartBloom, TankId, amount: 100),
                    Heal(CastAt + (index * ObservedIntervalMs), Spells.HeartBloom, AllyId, amount: 100),
                }),
            ]);

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();

        bloom.ExpectedReleases.ShouldBe(SylvieKit.HeartBloomDurationMs / SylvieKit.HeartBloomTickIntervalMs);
        bloom.ExpectedReleases.ShouldBe(8);
        bloom.Releases.Count.ShouldBe(8);
        bloom.Effective.ShouldBe(1_600);
        bloom.ReleasedInFull.ShouldBeTrue();
    }

    [Fact]
    public async Task ACastNearThePullEndExpectsOnlyTheReleasesBeforeIt()
    {
        var parser = await Analyze(
            Cast(PullEnd - 4_000, Spells.HeartBloom),
            Heal(PullEnd - 3_500, Spells.FluttercallHealHot, TankId, amount: 1_000));

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();

        bloom.ExpectedReleases.ShouldBe(2);
    }

    [Fact]
    public async Task ATickWithNothingStoredIsNotAnExpectedRelease()
    {
        var parser = await Analyze(
            [
                Cast(CastAt, Spells.HeartBloom),
                Heal(CastAt + 4_500, Spells.FluttercallHealHot, TankId, amount: 1_000),
                .. Enumerable.Range(3, 6).Select(index =>
                    Heal(CastAt + (index * ObservedIntervalMs), Spells.HeartBloom, TankId, amount: 100)),
            ]);

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();

        bloom.ExpectedReleases.ShouldBe(6);
        bloom.Releases.Count.ShouldBe(6);
        bloom.ReleasedInFull.ShouldBeTrue();
    }

    [Fact]
    public async Task ABloomWithUnderOneStoredExpectsNoRelease()
    {
        var parser = await Analyze(
            Cast(CastAt, Spells.HeartBloom),
            Heal(CastAt + 500, Spells.FluttercallHealHot, TankId, amount: 8));

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();

        (8 * bloom.StoredShare).ShouldBeLessThan(SylvieKit.HeartBloomMinimumRelease);
        bloom.ExpectedReleases.ShouldBe(0);
        bloom.Releases.ShouldBeEmpty();
    }

    [Fact]
    public async Task TwoBloomsAliveAtOnceEachKeepTheirOwnReleases()
    {
        var parser = await Analyze(
            Combatant(SylvieTalents.FlowerPower),
            Cast(PullStart + 1_000, Spells.HeartBloom),
            Heal(PullStart + 3_000, Spells.HeartBloom, TankId, amount: 100),
            Heal(PullStart + 5_000, Spells.HeartBloom, TankId, amount: 100),
            Cast(PullStart + 6_000, Spells.HeartBloom),
            Heal(PullStart + 7_000, Spells.HeartBloom, TankId, amount: 100),
            Heal(PullStart + 8_000, Spells.HeartBloom, AllyId, amount: 50),
            Heal(PullStart + 9_000, Spells.HeartBloom, TankId, amount: 100),
            Heal(PullStart + 10_000, Spells.HeartBloom, AllyId, amount: 50),
            Heal(PullStart + 22_000, Spells.HeartBloom, AllyId, amount: 50));

        var casts = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts;

        casts.Count.ShouldBe(2);
        casts[0].Releases.Count.ShouldBe(4);
        casts[0].Effective.ShouldBe(400);
        casts[1].Releases.Count.ShouldBe(3);
        casts[1].Effective.ShouldBe(150);
    }

    [Fact]
    public async Task BloomsPulsingAtTheSameMomentEachTakeOneHeal()
    {
        var parser = await Analyze(
            Combatant(SylvieTalents.FlowerPower),
            Cast(PullStart + 1_000, Spells.HeartBloom),
            Heal(PullStart + 3_000, Spells.HeartBloom, TankId, amount: 100),
            Heal(PullStart + 5_000, Spells.HeartBloom, TankId, amount: 100),
            Cast(PullStart + 5_000, Spells.HeartBloom),
            Heal(PullStart + 7_000, Spells.HeartBloom, TankId, amount: 100),
            Heal(PullStart + 7_000, Spells.HeartBloom, AllyId, amount: 10),
            Heal(PullStart + 9_000, Spells.HeartBloom, TankId, amount: 100),
            Heal(PullStart + 9_000, Spells.HeartBloom, AllyId, amount: 10));

        var casts = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts;

        casts.Count.ShouldBe(2);
        casts[0].Releases.Count.ShouldBe(4);
        casts[0].Effective.ShouldBe(400);
        casts[1].Releases.Count.ShouldBe(2);
        casts[1].Effective.ShouldBe(20);
    }

    [Fact]
    public async Task EachReleaseHealsForTheFlutterflyHealingStoredSinceTheCast()
    {
        var share = TalentTuning.FlowerPower.Charges_AccumulatedHealScaler;
        var flutterflyHeals = new (int Offset, long Amount, long Overheal)[]
        {
            (500, 1_000, 250),
            (1_500, 600, 0),
            (3_000, 1_800, 700),
            (5_000, 2_400, 100),
            (7_000, 900, 1_500),
            (9_500, 3_000, 0),
            (12_000, 1_200, 300),
            (15_000, 2_000, 1_000),
        };

        long StoredBy(int offset) => (long)Math.Round(share * flutterflyHeals
            .Where(heal => heal.Offset <= offset)
            .Sum(heal => heal.Amount + heal.Overheal));

        var releases = Enumerable.Range(1, 8)
            .Select(index => index * ObservedIntervalMs)
            .ToList();

        var parser = await Analyze(
            Combatant(SylvieTalents.FlowerPower),
            [
                Cast(CastAt, Spells.HeartBloom),
                .. flutterflyHeals
                    .Select(heal => (Timestamp: CastAt + heal.Offset, Event: (Event)Heal(CastAt + heal.Offset, Spells.FluttercallHealHot, TankId, heal.Amount, heal.Overheal)))
                    .Concat(releases.SelectMany(offset => new[]
                    {
                        (Timestamp: CastAt + offset, Event: (Event)Heal(CastAt + offset, Spells.HeartBloom, TankId, StoredBy(offset))),
                        (Timestamp: CastAt + offset, Event: (Event)Heal(CastAt + offset, Spells.HeartBloom, AllyId, StoredBy(offset))),
                    }))
                    .OrderBy(entry => entry.Timestamp)
                    .Select(entry => entry.Event),
            ]);

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();

        bloom.Releases.Count.ShouldBe(8);
        bloom.StoredShare.ShouldBe(share);
        bloom.Stored.ShouldBe(StoredBy(releases[^1]));
        bloom.Effective.ShouldBe(2 * releases.Sum(StoredBy));
        bloom.Releases.Select(release => release.Stored).ShouldBe(releases.Select(StoredBy));
        bloom.Releases.Select(release => release.HealPerAlly).ShouldBe(releases.Select(StoredBy));
        bloom.HealPerAlly.ShouldBe(releases.Sum(StoredBy));
    }

    [Fact]
    public async Task WithoutTheMysticOrInBloomEveryReleaseHasScaleOne()
    {
        var bloom = await BloomWithEightReleases(Combatant(SylvieTalents.FlowerPower));

        bloom.Releases.Count.ShouldBe(8);
        bloom.Releases.ShouldAllBe(release => release.Scale == 1.0);
        bloom.Releases.ShouldAllBe(release => release.HealPerAlly == release.Stored);
    }

    [Fact]
    public async Task InBloomIncreasesTheFirstReleases()
    {
        var bloom = await BloomWithEightReleases(Combatant(SylvieTalents.FlowerPower, SylvieTalents.InBloom));

        SylvieKit.InBloomReleases.ShouldBe((int)TalentTuning.InBloom.IncreasedEarlyPulses_NumberOfPulses);
        bloom.Releases.Count.ShouldBeGreaterThan(SylvieKit.InBloomReleases);
        bloom.Releases.Take(SylvieKit.InBloomReleases)
            .ShouldAllBe(release => release.Scale == TalentTuning.InBloom.IncreasedEarlyPulses_HealScale);
        bloom.Releases.Skip(SylvieKit.InBloomReleases).ShouldAllBe(release => release.Scale == 1.0);
        bloom.Releases[0].HealPerAlly.ShouldBe(
            (long)Math.Round(FedPerBloom * bloom.StoredShare * TalentTuning.InBloom.IncreasedEarlyPulses_HealScale));
    }

    [Fact]
    public async Task InBloomCountsATickWithHealingStoredAndNoAllyHealed()
    {
        var bloom = await BloomWithReleasesOn(
            Combatant(SylvieTalents.FlowerPower, SylvieTalents.InBloom),
            fedAfterMs: 500,
            Enumerable.Range(3, 6));

        SylvieKit.InBloomReleases.ShouldBe(4);
        bloom.ExpectedReleases.ShouldBe(8);
        bloom.Releases.Count.ShouldBe(6);
        bloom.Releases.Take(2).ShouldAllBe(release => release.Scale == TalentTuning.InBloom.IncreasedEarlyPulses_HealScale);
        bloom.Releases.Skip(2).ShouldAllBe(release => release.Scale == 1.0);
    }

    [Fact]
    public async Task InBloomDoesNotCountATickWithNothingStored()
    {
        var bloom = await BloomWithReleasesOn(
            Combatant(SylvieTalents.FlowerPower, SylvieTalents.InBloom),
            fedAfterMs: 4_500,
            Enumerable.Range(3, 6));

        bloom.ExpectedReleases.ShouldBe(6);
        bloom.Releases.Count.ShouldBe(6);
        bloom.Releases.Take(SylvieKit.InBloomReleases)
            .ShouldAllBe(release => release.Scale == TalentTuning.InBloom.IncreasedEarlyPulses_HealScale);
        bloom.Releases.Skip(SylvieKit.InBloomReleases).ShouldAllBe(release => release.Scale == 1.0);
    }

    [Fact]
    public async Task ABloomDestroyedBetweenTicksReleasesForTheTimeSinceItsLastRelease()
    {
        const int sinceLastRelease = 500;

        var parser = await Analyze(
            Cast(CastAt, Spells.HeartBloom),
            Heal(CastAt + 500, Spells.FluttercallHealHot, TankId, amount: FedPerBloom),
            Heal(CastAt + ObservedIntervalMs, Spells.HeartBloom, TankId, amount: 100),
            Heal(CastAt + (2 * ObservedIntervalMs), Spells.HeartBloom, TankId, amount: 100),
            Heal(CastAt + (2 * ObservedIntervalMs) + sinceLastRelease, Spells.HeartBloom, TankId, amount: 25));

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();
        var expected = sinceLastRelease / (double)SylvieKit.HeartBloomTickIntervalMs;

        bloom.Releases.Count.ShouldBe(3);
        bloom.Releases[0].Scale.ShouldBe(1.0);
        bloom.Releases[1].Scale.ShouldBe(1.0);
        bloom.Releases[2].Scale.ShouldBe(expected, ScalePrecision);
        bloom.Releases[2].HealPerAlly.ShouldBe((long)Math.Round(bloom.Releases[2].Stored * expected));
    }

    [Fact]
    public async Task AReleaseOnTheLastTickAfterALateReleaseHasScaleOne()
    {
        const int lateBy = 330;

        var parser = await Analyze(
            [
                Cast(CastAt, Spells.HeartBloom),
                Heal(CastAt + 500, Spells.FluttercallHealHot, TankId, amount: FedPerBloom),
                .. Enumerable.Range(1, 6).Select(index =>
                    Heal(CastAt + (index * ObservedIntervalMs), Spells.HeartBloom, TankId, amount: 100)),
                Heal(CastAt + (7 * ObservedIntervalMs) + lateBy, Spells.HeartBloom, TankId, amount: 100),
                Heal(CastAt + SylvieKit.HeartBloomDurationMs + 5, Spells.HeartBloom, TankId, amount: 100),
            ]);

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();

        bloom.Releases.Count.ShouldBe(8);
        bloom.Releases.ShouldAllBe(release => release.Scale == 1.0);
    }

    [Theory]
    [InlineData(new[] { 1 }, 1)]
    [InlineData(new[] { 2 }, 2)]
    [InlineData(new[] { 1, 1 }, 2)]
    [InlineData(new[] { 1, 2 }, 3)]
    [InlineData(new[] { 2, 2 }, 4)]
    [InlineData(new[] { 1, 1, 2 }, 4)]
    public async Task TheMysticMultipliesEachReleaseByThePowerOfItsSummedLevels(int[] levels, int tier)
    {
        const int spiritRating = 200;

        var combatant = CombatantWithTheMystic(levels, spiritRating);
        var spirit = await SpiritOf(combatant);
        var expected = MysticScale(tier, spirit);

        var bloom = await BloomWithEightReleases(combatant);

        spirit.ShouldBeGreaterThan(0.0);
        spirit.ShouldBeLessThan(GlyphTuning.TheMystic.SpiritThreshold[tier - 1]);
        expected.ShouldBeGreaterThan(1.0);
        bloom.Releases.Count.ShouldBe(8);
        bloom.Releases.ShouldAllBe(release => Math.Abs(release.Scale - expected) < ScalePrecision);
        bloom.Releases[0].HealPerAlly.ShouldBe((long)Math.Round(FedPerBloom * bloom.StoredShare * expected));
        bloom.Releases[0].Stored.ShouldBe((long)Math.Round(FedPerBloom * bloom.StoredShare));
    }

    [Fact]
    public async Task TheMysticCountsSpiritOnlyUpToItsThreshold()
    {
        const int tier = 4;
        const int spiritRating = 2_000;

        var combatant = CombatantWithTheMystic([tier], spiritRating);
        var threshold = GlyphTuning.TheMystic.SpiritThreshold[tier - 1];
        var expected = MysticScale(tier, threshold);

        var bloom = await BloomWithEightReleases(combatant);

        (await SpiritOf(combatant)).ShouldBeGreaterThan(threshold);
        bloom.Releases.Count.ShouldBe(8);
        bloom.Releases.ShouldAllBe(release => Math.Abs(release.Scale - expected) < ScalePrecision);
    }

    [Fact]
    public async Task TheMysticCountsTheSpiritOraclesForesightGives()
    {
        const int tier = 1;
        const int spiritRating = 200;

        var withoutGem = CombatantWithTheMystic([tier], spiritRating);
        var withGem = CombatantWithTheMystic([tier], spiritRating, sapphire: GemRankPower.Rank9);

        var without = await BloomWithEightReleases(withoutGem);
        var with = await BloomWithEightReleases(withGem);

        var fromRating = (await StatsOf(withoutGem)).SpiritPercentage(spiritRating);
        var fromGem = (await StatsOf(withGem)).AdditionalSpirit;

        (await StatsOf(withoutGem)).AdditionalSpirit.ShouldBe(0.0);
        fromGem.ShouldBeGreaterThan(0.0);
        without.Releases[0].Scale.ShouldBe(MysticScale(tier, fromRating), ScalePrecision);
        with.Releases[0].Scale.ShouldBe(MysticScale(tier, fromRating + fromGem), ScalePrecision);
        with.Releases[0].Scale.ShouldBeGreaterThan(without.Releases[0].Scale);
    }

    [Fact]
    public async Task TheMysticCountsTheSpiritThePlayerHasAtEachRelease()
    {
        const int tier = 4;
        const int spiritRating = 200;
        const int stacks = 5;

        var combatant = CombatantWithTheMystic([tier], spiritRating);
        var spirit = await SpiritOf(combatant);

        var parser = await Analyze(
            combatant,
            Cast(CastAt, Spells.HeartBloom),
            Heal(CastAt + 500, Spells.FluttercallHealHot, TankId, amount: FedPerBloom),
            Heal(CastAt + ObservedIntervalMs, Spells.HeartBloom, TankId, amount: 100),
            ApplyBuff(CastAt + 3_000, Items.HarmoniousSoulII, PlayerId),
            ApplyBuffStack(CastAt + 3_500, Items.HarmoniousSoulII, PlayerId, stacks),
            Heal(CastAt + (2 * ObservedIntervalMs), Spells.HeartBloom, TankId, amount: 100));

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();
        var raised = parser.GetModule<StatTracker>().ShouldNotBeNull().CurrentSpiritPercentage;

        raised.ShouldBeGreaterThan(spirit);
        bloom.Releases.Count.ShouldBe(2);
        bloom.Releases[0].Scale.ShouldBe(MysticScale(tier, spirit), ScalePrecision);
        bloom.Releases[1].Scale.ShouldBe(MysticScale(tier, raised), ScalePrecision);
    }

    [Fact]
    public async Task WhereBlueyWasIsRecordedOnTheCast()
    {
        var parser = await Analyze(
            ApplyBuff(PullStart + 500, Spells.FluttercallProtectBuff, TankId),
            Cast(PullStart + 1_000, Spells.HeartBloom),
            RemoveBuff(PullStart + 2_000, Spells.FluttercallProtectBuff, TankId),
            ApplyBuff(PullStart + 2_000, Spells.FluttercallEmbraceBuff, PlayerId),
            Cast(PullStart + 3_000, Spells.HeartBloom));

        var casts = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts;

        casts[0].BlueyOnAlly.ShouldBeTrue();
        casts[0].BlueyAssigned.ShouldBeTrue();
        casts[1].BlueyOnAlly.ShouldBeFalse();
        casts[1].BlueyAssigned.ShouldBeTrue();
    }

    [Fact]
    public async Task ACastWithBlueyNowhereReadsAsUnassigned()
    {
        var parser = await Analyze(Cast(PullStart + 1_000, Spells.HeartBloom));

        var analyzer = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer;

        analyzer.CastsWithoutBluey.ShouldBe(1);
        analyzer.CastsWithBlueyOnAlly.ShouldBe(0);
    }

    private const long FedPerBloom = 10_000;

    /// <summary>One Heart Bloom fed <see cref="FedPerBloom"/> before its first tick, with a release on each of its eight ticks.</summary>
    private static Task<HeartBloomCast> BloomWithEightReleases(CombatantInfoEvent combatant) =>
        BloomWithReleasesOn(combatant, fedAfterMs: 500, Enumerable.Range(1, 8));

    /// <summary>One Heart Bloom fed <see cref="FedPerBloom"/> at <paramref name="fedAfterMs"/> after its cast, with a release on each of <paramref name="ticks"/>.</summary>
    private static async Task<HeartBloomCast> BloomWithReleasesOn(CombatantInfoEvent combatant, int fedAfterMs, IEnumerable<int> ticks)
    {
        var parser = await Analyze(
            combatant,
            [
                Cast(CastAt, Spells.HeartBloom),
                Heal(CastAt + fedAfterMs, Spells.FluttercallHealHot, TankId, amount: FedPerBloom),
                .. ticks.Select(tick =>
                    Heal(CastAt + (tick * ObservedIntervalMs), Spells.HeartBloom, TankId, amount: 100)),
            ]);

        return parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();
    }

    private static async Task<StatTracker> StatsOf(CombatantInfoEvent combatant) =>
        (await Analyze(combatant)).GetModule<StatTracker>().ShouldNotBeNull();

    /// <summary>The Spirit of <paramref name="combatant"/> from its rating alone.</summary>
    private static async Task<double> SpiritOf(CombatantInfoEvent combatant) =>
        (await StatsOf(combatant)).SpiritPercentage(combatant.Spirit);

    private static double MysticScale(int tier, double spirit) =>
        1 + (Math.Min(spirit, GlyphTuning.TheMystic.SpiritThreshold[tier - 1])
            * GlyphTuning.TheMystic.PowerValuesPerSpiritAmountInPercentage[tier - 1]
            / GlyphTuning.TheMystic.SpiritAmountPerPowerInPercentage[tier - 1]);
}
