using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common.Spells;
using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Core.FellowshipLogs;
using FellowshipAnalyzer.Core.UI.Guides;

using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using Xunit;

using ItemSpells = FellowshipAnalyzer.Core.Common.Items.Items;
using XavianSpells = FellowshipAnalyzer.Core.Common.Spells.Xavian.Spells;

namespace FellowshipAnalyzer.Core.Tests.Analysis;

public sealed class InterruptAnalyzerTests
{
    [Fact]
    public async Task InterruptCastFollowedByAnInterruptEventInterruptedASpell()
    {
        var parser = await AnalyzeAsync(
            Cast(150, XavianSpells.Interrupt),
            Interrupt(151, XavianSpells.Interrupt));

        var analyzer = FirstPull(parser);
        var cast = analyzer.Casts.ShouldHaveSingleItem();
        cast.InterruptedSpell.ShouldBeTrue();
        cast.Timestamp.ShouldBe(150);
        cast.Ability.FSLID.ShouldBe(XavianSpells.Interrupt.FSLID);
        analyzer.Interrupted.ShouldBe(1);
        analyzer.InterruptedShare.ShouldBe(1);
    }

    [Fact]
    public async Task InterruptCastWithNoInterruptEventInterruptedNothing()
    {
        var parser = await AnalyzeAsync(Cast(150, XavianSpells.Interrupt));

        var analyzer = FirstPull(parser);
        analyzer.Casts.ShouldHaveSingleItem().InterruptedSpell.ShouldBeFalse();
        analyzer.Interrupted.ShouldBe(0);
        analyzer.InterruptedShare.ShouldBe(0);
    }

    [Fact]
    public async Task InterruptEventPastTheWindowLeavesTheCastInterruptingNothing()
    {
        var parser = await AnalyzeAsync(
            Cast(150, XavianSpells.Interrupt),
            Interrupt(150 + InterruptAnalyzer.InterruptWindowMs + 1, XavianSpells.Interrupt));

        var analyzer = FirstPull(parser);
        analyzer.Casts.ShouldHaveSingleItem().InterruptedSpell.ShouldBeFalse();
    }

    [Fact]
    public async Task InterruptEventMarksOneCastOnly()
    {
        var parser = await AnalyzeAsync(
            Cast(150, XavianSpells.Interrupt),
            Cast(155, XavianSpells.Interrupt),
            Interrupt(156, XavianSpells.Interrupt));

        var analyzer = FirstPull(parser);
        analyzer.Casts.Select(cast => cast.InterruptedSpell).ShouldBe([false, true]);
    }

    [Fact]
    public async Task CastOfAnAbilityThatInterruptsNoSpellIsNotCounted()
    {
        SpellRegistry.Get(XavianSpells.BrilliantFlash.FSLID).InterruptsSpell.ShouldBeNull();

        var parser = await AnalyzeAsync(
            Cast(150, XavianSpells.BrilliantFlash),
            Interrupt(151, XavianSpells.BrilliantFlash));

        var analyzer = FirstPull(parser);
        analyzer.Casts.ShouldBeEmpty();
        analyzer.InterruptedShare.ShouldBe(0);
    }

    [Fact]
    public async Task EachPullIsCountedAlone()
    {
        var parser = await AnalyzeAsync(
            Cast(150, XavianSpells.Interrupt),
            Interrupt(151, XavianSpells.Interrupt),
            Cast(250, XavianSpells.Interrupt),
            Cast(550, XavianSpells.Interrupt));

        parser.InterruptAnalyzers.Count.ShouldBe(2);
        var first = parser.InterruptAnalyzers[0].Analyzer;
        var second = parser.InterruptAnalyzers[1].Analyzer;
        first.Casts.Count.ShouldBe(2);
        first.Interrupted.ShouldBe(1);
        first.InterruptedShare.ShouldBe(0.5);
        second.Casts.Count.ShouldBe(1);
        second.Interrupted.ShouldBe(0);
        parser.For(parser.Pulls[1]).InterruptAnalyzer.ShouldBeSameAs(second);
    }

    [Fact]
    public async Task RelicInterjectSpellCounts()
    {
        var parser = await AnalyzeAsync(
            Cast(150, ItemSpells.InterjectSpell),
            Interrupt(150, ItemSpells.InterjectSpell));

        var analyzer = FirstPull(parser);
        analyzer.Casts.ShouldHaveSingleItem().InterruptedSpell.ShouldBeTrue();
    }

    [Theory]
    [InlineData(20, 20, QualitativePerformance.Perfect)]
    [InlineData(96, 100, QualitativePerformance.Perfect)]
    [InlineData(19, 20, QualitativePerformance.Good)]
    [InlineData(9, 10, QualitativePerformance.Good)]
    [InlineData(3, 4, QualitativePerformance.Ok)]
    [InlineData(74, 100, QualitativePerformance.Fail)]
    public void TierRatesTheShareThatInterruptedASpell(int interrupted, int casts, QualitativePerformance expected) =>
        InterruptTiers.For(interrupted, casts).ShouldBe(expected);

    [Fact]
    public void PullBelowTheMinimumCastsHasNoTier()
    {
        InterruptTiers.ForPull(InterruptTiers.MinimumPullCasts - 1, InterruptTiers.MinimumPullCasts - 1).ShouldBeNull();
        InterruptTiers.ForPull(InterruptTiers.MinimumPullCasts, InterruptTiers.MinimumPullCasts).ShouldBe(QualitativePerformance.Perfect);
        InterruptTiers.For(0, 0).ShouldBeNull();
    }

    private static InterruptAnalyzer FirstPull(PullSurfaceCombatLogParser parser)
    {
        parser.InterruptAnalyzers.Count.ShouldBe(2);
        parser.InterruptAnalyzers[1].Analyzer.Casts.ShouldBeEmpty();
        return parser.InterruptAnalyzers[0].Analyzer;
    }

    internal static async Task<PullSurfaceCombatLogParser> AnalyzeAsync(params Event[] events)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreAnalysisServices();
        services.AddCoreAnalysis();
        services.AddPullSurfaceAnalysis();
        var provider = services.BuildServiceProvider();

        var parser = provider.GetRequiredService<PullSurfaceCombatLogParser>();
        var pulls = new List<DungeonPull>
        {
            new(Id: 1, EncounterId: 0, Kill: null, StartTime: 100, EndTime: 300, Name: "P0", EnemyNpcs: null),
            new(Id: 2, EncounterId: 42, Kill: true, StartTime: 500, EndTime: 700, Name: "P1", EnemyNpcs: null),
        };
        var dungeon = new ReportDungeon(Id: 0, Name: "Dungeon", EncounterId: 0, Kill: null,
            StartTime: 0, EndTime: 1000, Difficulty: null,
            FriendlyPlayers: null, CompletionPercentage: null, InProgress: false,
            DungeonPulls: pulls);

        await parser.Analyze([.. events], playerId: PlayerId, dungeon: dungeon);
        return parser;
    }

    internal const int PlayerId = 7;

    internal static CastEvent Cast(int timestamp, Spell spell) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = 11,
        Ability = new Ability { FSLID = spell.FSLID, Name = spell.Name },
        Target = new CastTarget(),
        Channel = new EndChannelEvent(),
    };

    internal static InterruptEvent Interrupt(int timestamp, Spell spell) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = 11,
        Ability = new Ability { FSLID = spell.FSLID, Name = spell.Name },
        ExtraAbility = new Ability { FSLID = 900001, Name = "Enemy Spell" },
    };

    private sealed class CastTarget : ICastTarget
    {
        public string Name { get; set; } = string.Empty;
        public int Id { get; set; }
        public int Guid { get; set; }
        public string Type { get; set; } = string.Empty;
        public string Icon { get; set; } = string.Empty;
    }
}
