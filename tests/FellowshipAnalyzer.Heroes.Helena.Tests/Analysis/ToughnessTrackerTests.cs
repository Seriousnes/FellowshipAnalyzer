using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Heroes.Helena.Modules;

using Shouldly;

using Xunit;

using Spells = FellowshipAnalyzer.Core.Common.Spells.Helena.Spells;

using static FellowshipAnalyzer.Heroes.Helena.Tests.Analysis.HelenaAnalysisFixture;
using FellowshipAnalyzer.Core.Common;

namespace FellowshipAnalyzer.Heroes.Helena.Tests.Analysis;

public sealed class ToughnessTrackerTests
{
    [Fact]
    public async Task AGeneratorCastAtMaximumToughness_CountsAsOvercap()
    {
        var tracker = await Analyze(
            Cast(PullStart + 1_000, Spells.ShieldSlam, toughness: 1_000));

        tracker.OvercappedCastsFor(Spells.ShieldSlam.FSLID).ShouldBe(1);
        tracker.GeneratorCastsFor(Spells.ShieldSlam.FSLID).ShouldBe(1);
        tracker.Overcaps.ShouldHaveSingleItem().SpellId.ShouldBe(Spells.ShieldSlam.FSLID.Value);
    }

    [Fact]
    public async Task AGeneratorCastBelowTheCap_IsCountedButNotOvercapped()
    {
        var tracker = await Analyze(
            Cast(PullStart + 1_000, Spells.ShieldSlam, toughness: 999));

        tracker.OvercappedCastsFor(Spells.ShieldSlam.FSLID).ShouldBe(0);
        tracker.GeneratorCastsFor(Spells.ShieldSlam.FSLID).ShouldBe(1);
        tracker.Overcaps.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheCapIsResolvedAgainstEachCastsOwnMaximum()
    {
        var tracker = await Analyze(
            Cast(PullStart + 1_000, Spells.Shockwave, toughness: 1_000, toughnessMax: 1_000),
            Cast(PullStart + 2_000, Spells.Shockwave, toughness: 1_000, toughnessMax: 4_000));

        tracker.GeneratorCastsFor(Spells.Shockwave.FSLID).ShouldBe(2);
        tracker.OvercappedCastsFor(Spells.Shockwave.FSLID).ShouldBe(1);
    }

    [Fact]
    public async Task EveryGeneratorIsAttributedSeparately()
    {
        var tracker = await Analyze(
            Cast(PullStart + 1_000, Spells.ShieldsUp, toughness: 1_000),
            Cast(PullStart + 2_000, Spells.Shockwave, toughness: 1_000),
            Cast(PullStart + 3_000, Spells.ShieldSlam, toughness: 1_000));

        tracker.OvercappedCastsFor(Spells.ShieldsUp.FSLID).ShouldBe(1);
        tracker.OvercappedCastsFor(Spells.Shockwave.FSLID).ShouldBe(1);
        tracker.OvercappedCastsFor(Spells.ShieldSlam.FSLID).ShouldBe(1);
        tracker.OvercappedCasts.ShouldBe(3);
        tracker.OvercappedCastShare.ShouldBe(1d);
    }

    [Fact]
    public async Task ANonGeneratorCastAtMaximumToughness_IsIgnored()
    {
        var tracker = await Analyze(
            Cast(PullStart + 1_000, Spells.MeasuredStrike, toughness: 1_000),
            Cast(PullStart + 2_000, Spells.HoldTheLine, toughness: 1_000));

        tracker.OvercappedCasts.ShouldBe(0);
        tracker.GeneratorCasts.ShouldBe(0);
        tracker.Overcaps.ShouldBeEmpty();
    }

    [Fact]
    public async Task ACastWithNoToughnessSnapshot_CountsButNeverOvercaps()
    {
        var tracker = await Analyze(Cast(PullStart + 1_000, Spells.ShieldSlam));

        tracker.GeneratorCastsFor(Spells.ShieldSlam.FSLID).ShouldBe(1);
        tracker.OvercappedCastsFor(Spells.ShieldSlam.FSLID).ShouldBe(0);
    }

    [Fact]
    public async Task ABlockTakenAtMaximumToughness_CountsAsOvercap()
    {
        var tracker = await Analyze(
            EnemyCast(PullStart + 500, 1_000),
            Block(PullStart + 1_000),
            EnemyCast(PullStart + 1_500, 500),
            Block(PullStart + 2_000));

        tracker.Blocks.ShouldBe(2);
        tracker.OvercappedBlocks.ShouldBe(1);
        tracker.OvercappedBlockShare.ShouldBe(0.5);
    }

    [Fact]
    public async Task ABlockAtMaximumInItsOwnResources_ReadsTheEarlierSampleBelowMaximum()
    {
        var tracker = await Analyze(
            EnemyCast(PullStart + 1_000, 500),
            Block(PullStart + 2_000, toughness: 1_000));

        tracker.Blocks.ShouldBe(1);
        tracker.OvercappedBlocks.ShouldBe(0);
    }

    [Fact]
    public async Task ABlockWithNoToughnessOfItsOwn_AfterASampleAtMaximum_CountsAsOvercap()
    {
        var tracker = await Analyze(
            EnemyCast(PullStart + 1_000, 1_000),
            Block(PullStart + 2_000));

        tracker.Blocks.ShouldBe(1);
        tracker.OvercappedBlocks.ShouldBe(1);
    }

    [Fact]
    public async Task ABlockWithNoEarlierSample_IsNotCounted()
    {
        var tracker = await Analyze(Block(PullStart + 1_000, toughness: 1_000));

        tracker.Blocks.ShouldBe(0);
        tracker.OvercappedBlocks.ShouldBe(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHitAndAnEnemyCastAtTheSameTimestamp_MitigateInTheBandOfTheEarlierSample(bool castFirst)
    {
        var hit = PhysicalHit(PullStart + 2_000, 1_000);
        var cast = EnemyCast(PullStart + 2_000, 100);

        var tracker = await Analyze(
            [EnemyCast(PullStart + 1_000, 1_000), .. castFirst ? new Event[] { cast, hit } : [hit, cast]]);

        tracker.MitigationBetween(PullStart, PullEnd).Mitigated.ShouldBe(MitigatedAt(tracker, 1.0, 1_000), Tolerance);
        MitigatedAt(tracker, 1.0, 1_000).ShouldNotBe(MitigatedAt(tracker, 0.1, 1_000));
    }

    [Fact]
    public async Task AHitWithADifferentToughnessOfItsOwn_ReadsTheEarlierSample()
    {
        var hit = PhysicalHit(PullStart + 2_000, 1_000, toughness: 100);

        var tracker = await Analyze(EnemyCast(PullStart + 1_000, 1_000), hit);

        tracker.BandBefore(hit).ShouldBe(ToughnessBands.For(1.0));
        tracker.ShareBefore(hit).ShouldBe(1.0);
        tracker.MitigationBetween(PullStart, PullEnd).Mitigated.ShouldBe(MitigatedAt(tracker, 1.0, 1_000), Tolerance);
    }

    private const double Tolerance = 0.001;

    private static double MitigatedAt(ToughnessTracker tracker, double share, long amount)
    {
        var reduction = tracker.DamageReductionIn(ToughnessBands.For(share));
        return amount / (1 - reduction) * reduction;
    }

    private static DamageEvent Block(int timestamp, int? toughness = null) =>
        DamageTaken(timestamp, 0, 10_000, 9_000, blocked: 1_000, hitType: HitType.Block, toughness: toughness);

    [Fact]
    public async Task ANonBlockHitAtMaximumToughness_IsNotABlockOvercap()
    {
        var tracker = await Analyze(
            DamageTaken(PullStart + 1_000, 500, 10_000, 9_500, toughness: 1_000));

        tracker.Blocks.ShouldBe(0);
        tracker.OvercappedBlocks.ShouldBe(0);
    }

    [Fact]
    public async Task NominalGenerationShares_ComeFromTheSeasonThreeStrengthScalers()
    {
        var byId = ToughnessTracker.Generators.ToDictionary(generator => generator.SpellId);

        byId[Spells.ShieldsUp.FSLID].NominalShare.ShouldBe(0.30, 0.001);
        byId[Spells.Shockwave.FSLID].NominalShare.ShouldBe(0.25, 0.001);
        byId[Spells.ShieldSlam.FSLID].NominalShare.ShouldBe(0.15, 0.001);
        ToughnessTracker.BlockGeneration.ShouldBe(0.24 / 7.7, 0.001);
    }

    private static async Task<ToughnessTracker> Analyze(params Event[] events)
    {
        var parser = await HelenaAnalysisFixture.Analyze(events);
        return parser.ToughnessTracker.ShouldNotBeNull();
    }
}
