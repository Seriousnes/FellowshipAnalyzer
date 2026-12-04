using System.Linq;

using FellowshipAnalyzer.Core;
using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common;
using FellowshipAnalyzer.Core.Common.Spells.Ardeos;
using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Core.FellowshipLogs;
using FellowshipAnalyzer.Heroes.Ardeos.Analysis;
using FellowshipAnalyzer.Heroes.Ardeos.Core;
using FellowshipAnalyzer.Heroes.Ardeos.Modules;

using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using Xunit;

namespace FellowshipAnalyzer.Heroes.Ardeos.Tests.Analysis;

public sealed class ArdeosDotUptimeAnalyzerTests
{
    private const int PlayerId = 7;
    private const int BossId = 99;
    private const int AddId = 50;
    private const int Enemy1 = 100;
    private const int Enemy2 = 200;
    private const int PullEnd = 60_000;

    private static readonly List<ReportActor> Actors =
    [
        new(PlayerId, "Ardeos", "Player", null, null, null),
        new(Enemy1, "Enemy 1", "NPC", null, null, null),
        new(Enemy2, "Enemy 2", "NPC", null, null, null),
    ];

    [Fact]
    public async Task Analyze_EveryEquippedDot_GetsAWindowFromItsApply()
    {
        var tracked = ArdeosDots.All.Where(dot => dot != ArdeosDots.Apocalypse).ToList();
        var events = new List<Event>();
        foreach (var dot in ArdeosDots.All)
        {
            events.Add(Apply(dot.Effect.FSLID, BossId, 1000));
            events.Add(Remove(dot.Effect.FSLID, BossId, 3000));
        }

        var (parser, analyzer) = await AnalyzeAsync(events);

        analyzer.Uptimes.Select(uptime => uptime.Dot).ShouldBe(tracked);
        foreach (var uptime in analyzer.Uptimes)
        {
            var window = uptime.Windows.ShouldHaveSingleItem();
            window.ShouldBe(new AuraWindow(1000, 3000));
        }

        var entry = parser.ArdeosDotAnalyzers.ShouldHaveSingleItem();
        entry.Pull.ArdeosDotAnalyzer.ShouldBeSameAs(analyzer);
        parser.For(entry.Pull).ArdeosDotAnalyzer.ShouldBeSameAs(analyzer);
    }

    [Fact]
    public async Task Analyze_ExplosivoEquipped_MeasuresApocalypse()
    {
        var events = new List<Event>
        {
            ExplosivoCombatant(),
            Apply(Spells.ApocalypseDot.FSLID, BossId, 1000),
            Remove(Spells.ApocalypseDot.FSLID, BossId, 4000),
        };

        var (_, analyzer) = await AnalyzeAsync(events);

        analyzer.For(ArdeosDots.Apocalypse).Windows.ShouldHaveSingleItem().ShouldBe(new AuraWindow(1000, 4000));
    }

    [Fact]
    public async Task Analyze_ExplosivoReappliedWhileActive_KeepsOneWindowWithoutRefreshes()
    {
        var events = new List<Event>
        {
            ExplosivoCombatant(),
            Apply(Spells.ApocalypseDot.FSLID, BossId, 1000, duration: 12000, appliedBy: Spells.ApocalypseExplosivo.FSLID),
            Cast(Spells.Apocalypse.FSLID, 11085),
            Cast(Spells.Apocalypse.FSLID, 21000),
            Cast(Spells.Apocalypse.FSLID, 29417),
            Remove(Spells.ApocalypseDot.FSLID, BossId, 41434),
        };

        var (_, analyzer) = await AnalyzeAsync(events);

        var apocalypse = analyzer.For(ArdeosDots.Apocalypse);
        apocalypse.Windows.ShouldHaveSingleItem().ShouldBe(new AuraWindow(1000, 41434));
        apocalypse.Applications.ShouldHaveSingleItem().AppliedBy.ShouldBe(Spells.ApocalypseExplosivo.FSLID.Value);
        apocalypse.Refreshes.ShouldBeEmpty();
        apocalypse.EarlyClips.ShouldBeEmpty();
        analyzer.Uptimes
            .Where(uptime => uptime.Dot.StackMethod == StackMethod.Refresh)
            .Select(uptime => uptime.Dot)
            .ShouldBe([ArdeosDots.SearingBlaze]);
    }

    [Fact]
    public async Task Analyze_SearingBlazeBossUptime_MatchesSearingBlazeUptimeAnalyzer()
    {
        var effect = Spells.SearingBlazeDot.FSLID;
        var events = new List<Event>
        {
            Apply(effect, BossId, 1000),
            Apply(effect, AddId, 2000),
            Tick(effect, AddId, 3000),
            Remove(effect, BossId, 9000),
            Apply(effect, BossId, 12000),
            Tick(effect, BossId, 16000),
            Tick(effect, BossId, 20000),
        };

        var (parser, analyzer) = await AnalyzeAsync(events);

        var reference = parser.SearingBlazeAnalyzers.ShouldHaveSingleItem().Analyzer.ShouldBeOfType<SearingBlazeUptimeAnalyzer>();
        var searingBlaze = analyzer.For(ArdeosDots.SearingBlaze);
        searingBlaze.Windows.ShouldBe(reference.Windows);
        searingBlaze.Uptime.ShouldBe(reference.Uptime, 0.0001);
        searingBlaze.GapCount.ShouldBe(reference.GapCount);
        searingBlaze.TotalGapMs.ShouldBe(reference.TotalGapMs);
    }

    [Fact]
    public async Task Analyze_OverlappingEngulfingFlames_KeepsOneWindowUntilTheLastRemove()
    {
        var effect = Spells.EngulfingFlamesDot.FSLID;
        var events = new List<Event>
        {
            Apply(effect, BossId, 1000),
            Apply(effect, BossId, 2000),
            Remove(effect, BossId, 6000),
            Remove(effect, BossId, 9000),
        };

        var (_, analyzer) = await AnalyzeAsync(events);

        var engulfingFlames = analyzer.For(ArdeosDots.EngulfingFlames);
        engulfingFlames.Windows.ShouldHaveSingleItem().ShouldBe(new AuraWindow(1000, 9000));
        engulfingFlames.GapCount.ShouldBe(0);
        engulfingFlames.Applications.Count.ShouldBe(2);
        engulfingFlames.Applications.ShouldAllBe(application => !application.Refresh && application.GapMs == null);
    }

    [Fact]
    public async Task Analyze_SearingBlazeRefreshes_StateTheTimeCarriedAndTheLimit()
    {
        var effect = Spells.SearingBlazeDot.FSLID;
        var events = new List<Event>
        {
            Apply(effect, BossId, 1000, duration: 30000, appliedBy: Spells.SearingBlaze.FSLID),
            Refresh(effect, BossId, 10000, duration: 39000, appliedBy: Spells.SearingBlaze.FSLID),
            Refresh(effect, BossId, 44646, duration: 34354, appliedBy: Spells.Apocalypse.FSLID),
        };

        var (_, analyzer) = await AnalyzeAsync(events);

        var searingBlaze = analyzer.For(ArdeosDots.SearingBlaze);
        searingBlaze.Applications.Count.ShouldBe(3);

        var first = searingBlaze.Applications[0];
        first.Refresh.ShouldBeFalse();
        first.GapMs.ShouldBeNull();
        first.AppliedBy.ShouldBe(Spells.SearingBlaze.FSLID.Value);

        var limited = searingBlaze.Applications[1];
        limited.Refresh.ShouldBeTrue();
        limited.CarriedMs.ShouldBe(9000);
        limited.ReachedCarryOverLimit.ShouldBeTrue();
        limited.ClippedEarly.ShouldBeTrue();
        limited.AppliedBy.ShouldBe(Spells.SearingBlaze.FSLID.Value);

        var carried = searingBlaze.Applications[2];
        carried.Refresh.ShouldBeTrue();
        carried.CarriedMs.ShouldBe(4354);
        carried.RemainingMs.ShouldBe(4354);
        carried.LostMs.ShouldBe(0);
        carried.ReachedCarryOverLimit.ShouldBeFalse();
        carried.ClippedEarly.ShouldBeFalse();
        carried.AppliedBy.ShouldBe(Spells.Apocalypse.FSLID.Value);

        searingBlaze.Refreshes.Count().ShouldBe(2);
        searingBlaze.EarlyClips.ShouldHaveSingleItem().ShouldBeSameAs(limited);
    }

    [Fact]
    public async Task Analyze_RefreshBounds_TakeTheLargerTimeLeft()
    {
        var effect = Spells.SearingBlazeDot.FSLID;
        var events = new List<Event>
        {
            Apply(effect, BossId, 1000, duration: 30000),
            Refresh(effect, BossId, 25000, duration: 33000),
            Remove(effect, BossId, 30000),
            Apply(effect, BossId, 31000, duration: 30000),
            Refresh(effect, BossId, 59000, duration: 37000),
        };

        var (_, analyzer) = await AnalyzeAsync(events);

        var applications = analyzer.For(ArdeosDots.SearingBlaze).Applications;

        var expectedEndLarger = applications[1];
        expectedEndLarger.CarriedMs.ShouldBe(3000);
        expectedEndLarger.RemainingMs.ShouldBe(6000);
        expectedEndLarger.LostMs.ShouldBe(3000);
        expectedEndLarger.ClippedEarly.ShouldBeTrue();

        var carriedLarger = applications[3];
        carriedLarger.CarriedMs.ShouldBe(7000);
        carriedLarger.RemainingMs.ShouldBe(7000);
        carriedLarger.LostMs.ShouldBe(0);
        carriedLarger.ClippedEarly.ShouldBeFalse();
    }

    [Fact]
    public async Task Analyze_ReapplyAfterRemove_StatesTheGap()
    {
        var effect = Spells.SearingBlazeDot.FSLID;
        var events = new List<Event>
        {
            Apply(effect, BossId, 1000),
            Remove(effect, BossId, 5000),
            Apply(effect, BossId, 8000),
            Remove(effect, BossId, 12000),
        };

        var (_, analyzer) = await AnalyzeAsync(events);

        var searingBlaze = analyzer.For(ArdeosDots.SearingBlaze);
        searingBlaze.GapCount.ShouldBe(1);
        searingBlaze.Applications[1].Refresh.ShouldBeFalse();
        searingBlaze.Applications[1].GapMs.ShouldBe(3000);
        searingBlaze.LateReapplications.ShouldHaveSingleItem().Timestamp.ShouldBe(8000);
    }

    [Fact]
    public async Task Analyze_IncinerateStacks_StatePeakAndAverage()
    {
        var effect = Spells.IncinerateDot.FSLID;
        var events = new List<Event>
        {
            Apply(effect, BossId, 1000),
            Stack(effect, BossId, 2000, 2),
            Stack(effect, BossId, 3000, 3),
            Stack(effect, BossId, 4000, 4),
            Stack(effect, BossId, 5000, 5),
            Remove(effect, BossId, 11000),
        };

        var (_, analyzer) = await AnalyzeAsync(events);

        var incinerate = analyzer.For(ArdeosDots.Incinerate);
        incinerate.PeakStacks.ShouldBe(5);
        incinerate.AverageStacks.ShouldBe(4.0, 0.0001);
        incinerate.StackSamples.ShouldBe(
        [
            new DotStackSample(1000, 1),
            new DotStackSample(2000, 2),
            new DotStackSample(3000, 3),
            new DotStackSample(4000, 4),
            new DotStackSample(5000, 5),
            new DotStackSample(11000, 0),
        ]);
    }

    [Fact]
    public async Task Analyze_TrashPull_StatesPackUptime()
    {
        var effect = Spells.SearingBlazeDot.FSLID;
        var events = new List<Event>
        {
            Apply(effect, Enemy1, 1000),
            Apply(effect, Enemy2, 5000),
            Remove(effect, Enemy1, 11000),
            Remove(effect, Enemy2, 15000),
            Death(Enemy1, 21000),
            Death(Enemy2, 25000),
        };

        var (_, analyzer) = await AnalyzeAsync(events, TrashDungeon(), Actors);

        var searingBlaze = analyzer.For(ArdeosDots.SearingBlaze);
        searingBlaze.Targets.ShouldBe(2);
        searingBlaze.PackActiveMs.ShouldBe(20000);
        searingBlaze.PackUptime.ShouldNotBeNull().ShouldBe(0.5, 0.0001);
        searingBlaze.Applications.Count.ShouldBe(1);
        searingBlaze.PackApplications.Select(application => application.Timestamp).ShouldBe([1000, 5000]);
    }

    [Fact]
    public async Task Analyze_FireBallReapplied_MeasuresUptimeWithoutEarlyClips()
    {
        var effect = Spells.FireBallDot.FSLID;
        var events = new List<Event>
        {
            Apply(effect, BossId, 1000),
            Remove(effect, BossId, 5000),
            Apply(effect, BossId, 8000),
            Remove(effect, BossId, 12000),
        };

        var (_, analyzer) = await AnalyzeAsync(events);

        var fireBall = analyzer.For(ArdeosDots.FireBall);
        fireBall.Windows.Count.ShouldBe(2);
        fireBall.Uptime.ShouldBe(8000d / PullEnd, 0.0001);
        fireBall.Refreshes.ShouldBeEmpty();
        fireBall.EarlyClips.ShouldBeEmpty();
    }

    private static CombatantInfoEvent ExplosivoCombatant() => new()
    {
        SourceId = PlayerId,
        Talents = [],
        Gear = [new Item { Id = Legendaries.Explosivo.Id, Quality = 6 }],
    };

    private static ApplyDebuffEvent Apply(int effectId, int targetId, int timestamp, int? duration = null, int appliedBy = 0) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = targetId,
        Duration = duration,
        ExtraAbilityGameId = appliedBy,
        Ability = new Ability { Id = effectId },
    };

    private static RefreshDebuffEvent Refresh(int effectId, int targetId, int timestamp, int? duration = null, int appliedBy = 0) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = targetId,
        Duration = duration,
        ExtraAbilityGameId = appliedBy,
        Ability = new Ability { Id = effectId },
    };

    private static ApplyDebuffStackEvent Stack(int effectId, int targetId, int timestamp, int stack) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = targetId,
        Stack = stack,
        Ability = new Ability { Id = effectId },
    };

    private static RemoveDebuffEvent Remove(int effectId, int targetId, int timestamp) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = targetId,
        Ability = new Ability { Id = effectId },
    };

    private static CastEvent Cast(int abilityId, int timestamp) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        Ability = new Ability { Id = abilityId },
    };

    private static DamageEvent Tick(int effectId, int targetId, int timestamp) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = targetId,
        Amount = 1000,
        Ability = new Ability { Id = effectId },
    };

    private static DeathEvent Death(int targetId, int timestamp) => new()
    {
        Timestamp = timestamp,
        TargetId = targetId,
    };

    private static ReportDungeon BossDungeon() =>
        new(0, "", 1, null, 0, PullEnd, null, null, null);

    private static ReportDungeon TrashDungeon() =>
        new(0, "", 0, null, 0, PullEnd, null, null, null);

    private static async Task<(ArdeosCombatLogParser Parser, ArdeosDotUptimeAnalyzer Analyzer)> AnalyzeAsync(
        List<Event> events, ReportDungeon? dungeon = null, List<ReportActor>? actors = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreAnalysisServices();
        services.AddCoreAnalysis();
        services.AddArdeosAnalysis();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var parser = scope.ServiceProvider.GetRequiredService<ArdeosCombatLogParser>();
        if (actors is not null) parser.Actors = actors;
        await parser.Analyze(events, PlayerId, dungeon ?? BossDungeon());
        var analyzer = parser.ArdeosDotAnalyzers.ShouldHaveSingleItem().Analyzer.ShouldBeOfType<ArdeosDotUptimeAnalyzer>();
        return (parser, analyzer);
    }
}
