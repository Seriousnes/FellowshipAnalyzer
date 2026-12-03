using FellowshipAnalyzer.Core.Common.Spells.Sylvie;
using FellowshipAnalyzer.Heroes.Sylvie.Modules;

using Shouldly;

using Xunit;

using Spells = FellowshipAnalyzer.Core.Common.Spells.Sylvie.Spells;

using static FellowshipAnalyzer.Heroes.Sylvie.Tests.Analysis.SylvieAnalysisFixture;

namespace FellowshipAnalyzer.Heroes.Sylvie.Tests.Analysis;

public sealed class HeartBloomAnalyzerTests
{
    [Fact]
    public async Task OnlyFlutterflyHealingWhileTheBloomIsAliveIsStored()
    {
        const int cast = PullStart + 1_000;

        var parser = await Analyze(
            Heal(cast - 500, Spells.FluttercallHealHot, TankId, amount: 5_000),
            Cast(cast, Spells.HeartBloom),
            Heal(cast + 1_000, Spells.FluttercallHealHot, TankId, amount: 400, overheal: 600),
            Heal(cast + SylvieKit.HeartBloomDurationMs, Spells.FluttercallHealHot, AllyId, amount: 200, overheal: 800),
            Heal(cast + SylvieKit.HeartBloomDurationMs + 1, Spells.FluttercallHealHot, AllyId, amount: 7_000));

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
            Combatant(Core.Common.Spells.SylvieTalents.FlowerPower),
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
            Combatant(Core.Common.Spells.SylvieTalents.FlowerPower),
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
            Heal(PullStart + 3_000, Spells.HeartBloom, TankId, amount: 100),
            Heal(PullStart + 3_001, Spells.HeartBloom, AllyId, amount: 100),
            Heal(PullStart + 5_000, Spells.HeartBloom, TankId, amount: 100),
            Heal(PullStart + 7_000, Spells.HeartBloom, TankId, amount: 100));

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();

        bloom.Releases.ShouldBe(3);
        bloom.ReleasedInFull.ShouldBeFalse();
        SylvieKit.HeartBloomReleases.ShouldBe(8);
    }

    [Fact]
    public async Task UnderSpiritOfHeroismACastExpectsEightReleasesTwoSecondsApart()
    {
        const int cast = PullStart + 1_000;
        const int observedIntervalMs = 2_004;

        var parser = await Analyze(
            [
                ApplyBuff(PullStart + 500, Core.Common.Spells.Spells.SpiritOfHeroism, PlayerId),
                Cast(cast, Spells.HeartBloom),
                .. Enumerable.Range(1, 8).SelectMany(index => new[]
                {
                    Heal(cast + (index * observedIntervalMs), Spells.HeartBloom, TankId, amount: 100),
                    Heal(cast + (index * observedIntervalMs), Spells.HeartBloom, AllyId, amount: 100),
                }),
            ]);

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();

        bloom.ExpectedReleases.ShouldBe(SylvieKit.HeartBloomDurationMs / SylvieKit.HeartBloomTickIntervalMs);
        bloom.ExpectedReleases.ShouldBe(8);
        bloom.Releases.ShouldBe(8);
        bloom.Effective.ShouldBe(1_600);
        bloom.ReleasedInFull.ShouldBeTrue();
    }

    [Fact]
    public async Task ACastNearThePullEndExpectsOnlyTheReleasesBeforeIt()
    {
        var parser = await Analyze(Cast(PullEnd - 4_000, Spells.HeartBloom));

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();

        bloom.ExpectedReleases.ShouldBe(2);
    }

    [Fact]
    public async Task TwoBloomsAliveAtOnceEachKeepTheirOwnReleases()
    {
        var parser = await Analyze(
            Combatant(Core.Common.Spells.SylvieTalents.FlowerPower),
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
        casts[0].Releases.ShouldBe(4);
        casts[0].Effective.ShouldBe(400);
        casts[1].Releases.ShouldBe(3);
        casts[1].Effective.ShouldBe(150);
    }

    [Fact]
    public async Task BloomsPulsingAtTheSameMomentEachTakeOneHeal()
    {
        var parser = await Analyze(
            Combatant(Core.Common.Spells.SylvieTalents.FlowerPower),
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
        casts[0].Releases.ShouldBe(4);
        casts[0].Effective.ShouldBe(400);
        casts[1].Releases.ShouldBe(2);
        casts[1].Effective.ShouldBe(20);
    }

    [Fact]
    public async Task EachReleaseHealsForTheFlutterflyHealingStoredSinceTheCast()
    {
        const int cast = PullStart + 1_000;
        const int observedIntervalMs = 2_004;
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
            .Select(index => index * observedIntervalMs)
            .ToList();

        var parser = await Analyze(
            Combatant(Core.Common.Spells.SylvieTalents.FlowerPower),
            [
                Cast(cast, Spells.HeartBloom),
                .. flutterflyHeals
                    .Select(heal => (Timestamp: cast + heal.Offset, Event: (Core.Events.Event)Heal(cast + heal.Offset, Spells.FluttercallHealHot, TankId, heal.Amount, heal.Overheal)))
                    .Concat(releases.SelectMany(offset => new[]
                    {
                        (Timestamp: cast + offset, Event: (Core.Events.Event)Heal(cast + offset, Spells.HeartBloom, TankId, StoredBy(offset))),
                        (Timestamp: cast + offset, Event: (Core.Events.Event)Heal(cast + offset, Spells.HeartBloom, AllyId, StoredBy(offset))),
                    }))
                    .OrderBy(entry => entry.Timestamp)
                    .Select(entry => entry.Event),
            ]);

        var bloom = parser.HeartBloomAnalyzers.ShouldHaveSingleItem().Analyzer.Casts.ShouldHaveSingleItem();

        bloom.Releases.ShouldBe(8);
        bloom.StoredShare.ShouldBe(share);
        bloom.Stored.ShouldBe(StoredBy(releases[^1]));
        bloom.Effective.ShouldBe(2 * releases.Sum(StoredBy));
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
}
