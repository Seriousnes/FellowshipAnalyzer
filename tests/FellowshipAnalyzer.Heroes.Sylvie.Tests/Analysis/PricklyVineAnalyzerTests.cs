using FellowshipAnalyzer.Core.Common.Spells.Sylvie;
using FellowshipAnalyzer.Heroes.Sylvie.Modules;

using Shouldly;

using Xunit;

using CoreSpells = FellowshipAnalyzer.Core.Common.Spells.Spells;
using Spells = FellowshipAnalyzer.Core.Common.Spells.Sylvie.Spells;

using static FellowshipAnalyzer.Heroes.Sylvie.Tests.Analysis.SylvieAnalysisFixture;

namespace FellowshipAnalyzer.Heroes.Sylvie.Tests.Analysis;

public sealed class PricklyVineAnalyzerTests
{
    private static int RootsapWitherToDestroyMs =>
        SylvieKit.EnfeeblingRootsapTurretChannelDurationMs + SylvieKit.PricklyVineWitherToDestroyMs;

    [Fact]
    public void AVineIsDestroyedTheSumOfItsBlueprintDelaysAfterItsSpawn()
    {
        SylvieKit.PricklyVineSpawnToWitherMs.ShouldBe(29_505);
        SylvieKit.PricklyVineSpawnToDestroyMs.ShouldBe(31_505);
    }

    [Fact]
    public async Task OneCastVineIsAliveFromItsCastUntilItsDestruction()
    {
        var parser = await Analyze(Cast(PullStart, Spells.PricklyVine));

        var analyzer = parser.PricklyVineAnalyzers.ShouldHaveSingleItem().Analyzer;
        var tracker = parser.PricklyVineTracker.ShouldNotBeNull();
        var vine = tracker.Vines.ShouldHaveSingleItem();

        vine.Source.ShouldBe(PricklyVineSource.Cast);
        vine.Spawn.ShouldBe(PullStart);
        vine.Destroy.ShouldBe(PullStart + SylvieKit.PricklyVineSpawnToDestroyMs);
        tracker.LiveAt(PullStart).ShouldBe(1);
        tracker.LiveAt(PullStart + SylvieKit.PricklyVineSpawnToDestroyMs - 1).ShouldBe(1);
        tracker.LiveAt(PullStart + SylvieKit.PricklyVineSpawnToDestroyMs).ShouldBe(0);

        analyzer.VineCasts.ShouldBe(1);
        analyzer.VinesSpawned.ShouldBe((int)SpellTuning.PricklyVine.NumTurrets);
        analyzer.PeakLiveVines.ShouldBe(1);
        analyzer.NoVineMs.ShouldBe(analyzer.PullDurationMs - SylvieKit.PricklyVineSpawnToDestroyMs);
        analyzer.AverageLiveVines.ShouldBe(SylvieKit.PricklyVineSpawnToDestroyMs / (double)analyzer.PullDurationMs, 0.0001);
        analyzer.AverageFlutterflyHealingBonus.ShouldBe(SylvieKit.FlutterflyHealPerVine * analyzer.AverageLiveVines, 0.0001);
    }

    [Fact]
    public async Task ConcurrentVinesStack()
    {
        var parser = await Analyze(
            Cast(PullStart, Spells.PricklyVine),
            Cast(PullStart + 2_000, Spells.PricklyVine),
            Cast(PullStart + 4_000, Spells.PricklyVine));

        var analyzer = parser.PricklyVineAnalyzers.ShouldHaveSingleItem().Analyzer;

        analyzer.PeakLiveVines.ShouldBe(3);
        analyzer.NoVineMs.ShouldBe(analyzer.PullDurationMs - 4_000 - SylvieKit.PricklyVineSpawnToDestroyMs);
    }

    [Fact]
    public async Task AFluttercallJubileeCastSpawnsItsVines()
    {
        var parser = await Analyze(Cast(PullStart + 1_000, Spells.FluttercallJubilee));

        var analyzer = parser.PricklyVineAnalyzers.ShouldHaveSingleItem().Analyzer;
        var expected = (int)SpellTuning.FluttercallJubilee.NumOfTurrets;

        analyzer.VinesSpawnedBy(PricklyVineSource.FluttercallJubilee).ShouldBe(expected);
        analyzer.VinesSpawned.ShouldBe(expected);
        analyzer.PeakLiveVines.ShouldBe(expected);
        analyzer.VineCasts.ShouldBe(0);
    }

    [Fact]
    public async Task EachRisingSpiritGainOnThePlayerSpawnsOneVine()
    {
        var parser = await Analyze(
            ApplyBuff(PullStart + 1_000, CoreSpells.RisingSpirit, PlayerId),
            ApplyBuffStack(PullStart + 2_000, CoreSpells.RisingSpirit, PlayerId, 2),
            ApplyBuffStack(PullStart + 3_000, CoreSpells.RisingSpirit, PlayerId, 3));

        var analyzer = parser.PricklyVineAnalyzers.ShouldHaveSingleItem().Analyzer;

        analyzer.VinesSpawnedBy(PricklyVineSource.SpiritRefund).ShouldBe(3);
        analyzer.PeakLiveVines.ShouldBe(3);
    }

    [Fact]
    public async Task AnIronleafWardCastSpawnsVinesWithUnrelentingThicketEquipped()
    {
        var parser = await Analyze(
            CombatantWithLegendary(Legendaries.UnrelentingThicket.Id),
            Cast(PullStart + 1_000, Spells.IronleafWard, PlayerId));

        var analyzer = parser.PricklyVineAnalyzers.ShouldHaveSingleItem().Analyzer;

        analyzer.VinesSpawnedBy(PricklyVineSource.UnrelentingThicket)
            .ShouldBe((int)LegendaryTuning.UnrelentingThicket.NumberTurretsSpawned);
    }

    [Fact]
    public async Task AnIronleafWardCastSpawnsNoVineWithoutUnrelentingThicket()
    {
        var parser = await Analyze(Cast(PullStart + 1_000, Spells.IronleafWard, PlayerId));

        var analyzer = parser.PricklyVineAnalyzers.ShouldHaveSingleItem().Analyzer;

        analyzer.VinesSpawned.ShouldBe(0);
    }

    [Fact]
    public async Task EnfeeblingRootsapDestroysTheVineWitheringFirstEarlierThanItsOwnDestruction()
    {
        var parser = await Analyze(
            Cast(PullStart, Spells.PricklyVine),
            Cast(PullStart + 1_000, Spells.PricklyVine),
            Cast(PullStart + 2_000, Spells.EnfeeblingRootsap));

        var vines = parser.PricklyVineTracker.ShouldNotBeNull().Vines;

        vines[0].Commanded.ShouldBeTrue();
        vines[0].Destroy.ShouldBe(PullStart + 2_000 + RootsapWitherToDestroyMs);
        vines[0].Destroy.ShouldBeLessThan(PullStart + SylvieKit.PricklyVineSpawnToDestroyMs);
        vines[1].Commanded.ShouldBeFalse();
        vines[1].Destroy.ShouldBe(PullStart + 1_000 + SylvieKit.PricklyVineSpawnToDestroyMs);
    }

    [Fact]
    public async Task EnfeeblingRootsapDestroysTheVineWitheringFirstLaterThanItsOwnDestruction()
    {
        var rootsap = PullStart + 25_000;
        var parser = await Analyze(
            Cast(PullStart, Spells.PricklyVine),
            Cast(PullStart + 5_000, Spells.PricklyVine),
            Cast(rootsap, Spells.EnfeeblingRootsap));

        var vines = parser.PricklyVineTracker.ShouldNotBeNull().Vines;

        vines[0].Destroy.ShouldBe(rootsap + RootsapWitherToDestroyMs);
        vines[0].Destroy.ShouldBeGreaterThan(PullStart + SylvieKit.PricklyVineSpawnToDestroyMs);
        vines[1].Destroy.ShouldBe(PullStart + 5_000 + SylvieKit.PricklyVineSpawnToDestroyMs);
    }

    [Fact]
    public async Task ASecondEnfeeblingRootsapCommandsTheNextVine()
    {
        var parser = await Analyze(
            Cast(PullStart, Spells.PricklyVine),
            Cast(PullStart + 5_000, Spells.PricklyVine),
            Cast(PullStart + 6_000, Spells.EnfeeblingRootsap),
            Cast(PullStart + 7_000, Spells.EnfeeblingRootsap));

        var vines = parser.PricklyVineTracker.ShouldNotBeNull().Vines;

        vines[0].Destroy.ShouldBe(PullStart + 6_000 + RootsapWitherToDestroyMs);
        vines[1].Destroy.ShouldBe(PullStart + 7_000 + RootsapWitherToDestroyMs);
    }

    [Fact]
    public async Task EnfeeblingRootsapWithNoVineChangesNothing()
    {
        var parser = await Analyze(Cast(PullStart + 1_000, Spells.EnfeeblingRootsap));

        parser.PricklyVineTracker.ShouldNotBeNull().Vines.ShouldBeEmpty();
        parser.PricklyVineAnalyzers.ShouldHaveSingleItem().Analyzer.NoVineShare.ShouldBe(1d, 0.001);
    }

    [Fact]
    public async Task AVineSpawnedBeforeThePullCountsInThePullWhileAlive()
    {
        var spawn = PullStart - 500;
        var parser = await Analyze(Cast(spawn, Spells.PricklyVine));

        var analyzer = parser.PricklyVineAnalyzers.ShouldHaveSingleItem().Analyzer;
        var aliveInPullMs = spawn + SylvieKit.PricklyVineSpawnToDestroyMs - PullStart;

        analyzer.VinesSpawned.ShouldBe(0);
        analyzer.PeakLiveVines.ShouldBe(1);
        analyzer.NoVineMs.ShouldBe(analyzer.PullDurationMs - aliveInPullMs);
    }

    [Fact]
    public async Task VinesSpawnedAreCountedPerSource()
    {
        var parser = await Analyze(
            CombatantWithLegendary(Legendaries.UnrelentingThicket.Id),
            Cast(PullStart + 1_000, Spells.PricklyVine),
            Cast(PullStart + 2_000, Spells.PricklyVine),
            ApplyBuff(PullStart + 3_000, CoreSpells.RisingSpirit, PlayerId),
            Cast(PullStart + 4_000, Spells.FluttercallJubilee),
            Cast(PullStart + 5_000, Spells.IronleafWard, PlayerId));

        var analyzer = parser.PricklyVineAnalyzers.ShouldHaveSingleItem().Analyzer;
        var cast = 2 * (int)SpellTuning.PricklyVine.NumTurrets;
        var jubilee = (int)SpellTuning.FluttercallJubilee.NumOfTurrets;
        var thicket = (int)LegendaryTuning.UnrelentingThicket.NumberTurretsSpawned;

        analyzer.VinesSpawnedBy(PricklyVineSource.Cast).ShouldBe(cast);
        analyzer.VinesSpawnedBy(PricklyVineSource.SpiritRefund).ShouldBe(1);
        analyzer.VinesSpawnedBy(PricklyVineSource.FluttercallJubilee).ShouldBe(jubilee);
        analyzer.VinesSpawnedBy(PricklyVineSource.UnrelentingThicket).ShouldBe(thicket);
        analyzer.VinesSpawned.ShouldBe(cast + 1 + jubilee + thicket);
    }

    [Fact]
    public async Task OneLiveVineAddsItsShareOfAFlutterflyHeal()
    {
        var parser = await Analyze(
            Cast(PullStart, Spells.PricklyVine),
            Heal(PullStart + 5_000, Spells.FluttercallHealHot, AllyId, 1_030));

        var analyzer = parser.PricklyVineAnalyzers.ShouldHaveSingleItem().Analyzer;

        analyzer.FlutterflyHealingAdded.ShouldBe(30);
    }

    [Fact]
    public async Task EveryFlutterflyHealingSpellCounts()
    {
        var parser = await Analyze(
            Cast(PullStart, Spells.PricklyVine),
            Cast(PullStart, Spells.PricklyVine),
            Heal(PullStart + 5_000, Spells.FluttercallHealHot, AllyId, 1_060),
            Heal(PullStart + 6_000, Spells.FluttercallRestoreLife, AllyId, 1_060),
            Heal(PullStart + 7_000, Spells.FluttercallRestoreLifeHot, AllyId, 1_060),
            Heal(PullStart + 8_000, Spells.Nettlebolt, AllyId, 1_060));

        var analyzer = parser.PricklyVineAnalyzers.ShouldHaveSingleItem().Analyzer;

        analyzer.FlutterflyHealingAdded.ShouldBe(180);
    }

    [Fact]
    public async Task NoVinesAtAllReadsAsAWholePullWithoutOne()
    {
        var parser = await Analyze(
            Cast(PullStart + 1_000, Spells.Nettlebolt),
            Heal(PullStart + 5_000, Spells.FluttercallHealHot, AllyId, 1_030));

        var analyzer = parser.PricklyVineAnalyzers.ShouldHaveSingleItem().Analyzer;

        analyzer.VineCasts.ShouldBe(0);
        analyzer.VinesSpawned.ShouldBe(0);
        analyzer.NoVineShare.ShouldBe(1d, 0.001);
        analyzer.AverageLiveVines.ShouldBe(0d);
        analyzer.AverageFlutterflyHealingBonus.ShouldBe(0d);
        analyzer.FlutterflyHealingAdded.ShouldBe(0);
    }
}
