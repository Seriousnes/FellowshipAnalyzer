using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common.Items;
using FellowshipAnalyzer.Core.Common.Spells;
using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Core.FellowshipLogs;

using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using Xunit;

using CoreSpells = FellowshipAnalyzer.Core.Common.Spells.Spells;

namespace FellowshipAnalyzer.Core.Tests.Analysis;

public sealed class DowntimeAnalyzerTests
{
    private const int PlayerId = 7;
    private const int EnemyId = 100;
    private const int AllyId = 8;

    private static readonly int Gcd = Milliseconds(DowntimeSpells.Strike.GlobalCooldown);

    [Fact]
    public async Task BackToBackInstants_LeaveNoGapAndAFullyActivePull()
    {
        var analyzer = await AnalyzeSinglePull(
            1_000,
            1_000 + (Gcd * 4),
            Instant(1_000, DowntimeSpells.Strike),
            Instant(1_000 + Gcd, DowntimeSpells.Strike),
            Instant(1_000 + (Gcd * 2), DowntimeSpells.Strike),
            Instant(1_000 + (Gcd * 3), DowntimeSpells.Strike));

        analyzer.Gaps.ShouldBeEmpty();
        analyzer.ActiveMs.ShouldBe(Gcd * 4);
        analyzer.ActiveShare.ShouldBe(1);
        analyzer.Activities.Count.ShouldBe(4);
        analyzer.Activities.ShouldAllBe(activity => activity.Kind == CastActivityKind.Instant);
    }

    [Fact]
    public async Task AnIdleStretchBetweenGlobalCooldowns_IsAGapFromTheGlobalCooldownEnd()
    {
        var analyzer = await AnalyzeSinglePull(
            1_000,
            10_000 + Gcd,
            Instant(1_000, DowntimeSpells.Strike),
            Instant(10_000, DowntimeSpells.Strike));

        var gap = analyzer.Gaps.ShouldHaveSingleItem();
        gap.Start.ShouldBe(1_000 + Gcd);
        gap.End.ShouldBe(10_000);
        analyzer.DowntimeMs.ShouldBe(10_000 - (1_000 + Gcd));
        analyzer.ActiveMs.ShouldBe(Gcd * 2);
    }

    [Fact]
    public async Task AnIdleStretchUnderTheMinimum_CountsAsActive()
    {
        const int idleMs = DowntimeAnalyzer.MinimumGapMs - 1;

        var analyzer = await AnalyzeSinglePull(
            1_000,
            1_000 + Gcd + idleMs + Gcd,
            Instant(1_000, DowntimeSpells.Strike),
            Instant(1_000 + Gcd + idleMs, DowntimeSpells.Strike));

        analyzer.Gaps.ShouldBeEmpty();
        analyzer.ActiveShare.ShouldBe(1);
        analyzer.ActiveSegments.ShouldHaveSingleItem().DurationMs.ShouldBe((Gcd * 2) + idleMs);
    }

    [Fact]
    public async Task AnIdleStretchAtTheMinimum_IsAGap()
    {
        const int idleMs = DowntimeAnalyzer.MinimumGapMs;

        var analyzer = await AnalyzeSinglePull(
            1_000,
            1_000 + Gcd + idleMs + Gcd,
            Instant(1_000, DowntimeSpells.Strike),
            Instant(1_000 + Gcd + idleMs, DowntimeSpells.Strike));

        analyzer.Gaps.ShouldHaveSingleItem().DurationMs.ShouldBe(idleMs);
        analyzer.ActiveSegments.Count.ShouldBe(2);
    }

    [Fact]
    public async Task IdleAtThePullStartAndEnd_CountsAsGaps()
    {
        var analyzer = await AnalyzeSinglePull(
            1_000,
            20_000,
            Instant(5_000, DowntimeSpells.Strike));

        analyzer.Gaps.Count.ShouldBe(2);
        analyzer.Gaps[0].ShouldBe(new DowntimeGap(1_000, 5_000));
        analyzer.Gaps[1].ShouldBe(new DowntimeGap(5_000 + Gcd, 20_000));
        analyzer.ActiveMs.ShouldBe(Gcd);
    }

    [Fact]
    public async Task IdleUnderTheMinimumAtThePullEdges_CountsAsActive()
    {
        const int edgeMs = DowntimeAnalyzer.MinimumGapMs - 1;

        var analyzer = await AnalyzeSinglePull(
            1_000,
            1_000 + edgeMs + Gcd + edgeMs,
            Instant(1_000 + edgeMs, DowntimeSpells.Strike));

        analyzer.Gaps.ShouldBeEmpty();
        analyzer.ActiveShare.ShouldBe(1);
    }

    [Fact]
    public async Task APullWithNoCasts_IsOneGap()
    {
        var analyzer = await AnalyzeSinglePull(1_000, 9_000, Instant(500, DowntimeSpells.Strike));

        analyzer.Gaps.ShouldHaveSingleItem().ShouldBe(new DowntimeGap(1_000, 9_000));
        analyzer.ActiveMs.ShouldBe(0);
        analyzer.ActiveShare.ShouldBe(0);
    }

    [Fact]
    public async Task AHardCast_IsActiveFromItsBeginCastToItsCompletion()
    {
        const int begin = 1_000;
        const int completion = begin + 2_000;

        var analyzer = await AnalyzeSinglePull(
            begin,
            completion + Gcd,
            BeginCast(begin, DowntimeSpells.Bolt),
            Completion(completion, DowntimeSpells.Bolt),
            Instant(completion, DowntimeSpells.Strike));

        analyzer.Gaps.ShouldBeEmpty();
        var cast = analyzer.Activities[0];
        cast.Kind.ShouldBe(CastActivityKind.Cast);
        cast.Start.ShouldBe(begin);
        cast.Finish.ShouldBe(completion);
        cast.End.ShouldBe(completion);
    }

    [Fact]
    public async Task AHardCastShorterThanItsGlobalCooldown_IsActiveUntilTheGlobalCooldownEnds()
    {
        const int begin = 1_000;
        const int completion = begin + 500;

        var analyzer = await AnalyzeSinglePull(
            begin,
            begin + Gcd,
            BeginCast(begin, DowntimeSpells.Bolt),
            Completion(completion, DowntimeSpells.Bolt));

        analyzer.Activities.ShouldHaveSingleItem().End.ShouldBe(begin + Gcd);
        analyzer.ActiveShare.ShouldBe(1);
    }

    [Fact]
    public async Task TheGlobalCooldownOfAHardCast_RunsFromItsBeginCastNotItsCompletion()
    {
        const int begin = 1_000;
        const int completion = begin + 2_000;
        const int next = completion + 1_000;

        var analyzer = await AnalyzeSinglePull(
            begin,
            next + Gcd,
            BeginCast(begin, DowntimeSpells.Bolt),
            Completion(completion, DowntimeSpells.Bolt),
            Instant(next, DowntimeSpells.Strike));

        analyzer.Activities[0].GlobalCooldownEnd.ShouldBe(begin + Gcd);
        analyzer.Gaps.ShouldHaveSingleItem().ShouldBe(new DowntimeGap(completion, next));
    }

    [Fact]
    public async Task AChannelWithAnEnd_IsActiveUntilItsEnd()
    {
        const int begin = 1_000;
        const int end = begin + 2_500;

        var analyzer = await AnalyzeSinglePull(
            begin,
            end + Gcd,
            Instant(begin, DowntimeSpells.Torrent),
            BeginChannel(begin, DowntimeSpells.Torrent),
            EndChannel(end, DowntimeSpells.Torrent),
            Instant(end, DowntimeSpells.Strike));

        analyzer.Gaps.ShouldBeEmpty();
        var channel = analyzer.Activities[0];
        channel.Kind.ShouldBe(CastActivityKind.Channel);
        channel.Finish.ShouldBe(end);
        analyzer.Activities.Count(activity => activity.Ability.Id == DowntimeSpells.Torrent.Id).ShouldBe(1);
    }

    [Fact]
    public async Task AChannelWithNoEnd_RunsItsChannelTimeAndHasNoPairedInstant()
    {
        const int begin = 1_000;
        var channelEnd = begin + Milliseconds(DowntimeSpells.Torrent.ChannelDuration);

        var analyzer = await AnalyzeSinglePull(
            begin,
            channelEnd + 5_000,
            Instant(begin, DowntimeSpells.Torrent),
            BeginChannel(begin, DowntimeSpells.Torrent),
            Instant(channelEnd + 5_000 - Gcd, DowntimeSpells.Strike));

        var channel = analyzer.Activities[0];
        channel.Kind.ShouldBe(CastActivityKind.Channel);
        channel.Finish.ShouldBe(channelEnd);
        analyzer.Activities.Count(activity => activity.Ability.Id == DowntimeSpells.Torrent.Id).ShouldBe(1);
        analyzer.Gaps.ShouldHaveSingleItem().Start.ShouldBe(channelEnd);
    }

    [Fact]
    public async Task AChannelWithNoEnd_KeepsItsUnhastedChannelTimeUnderHaste()
    {
        const int begin = 1_000;
        var channelEnd = begin + Milliseconds(DowntimeSpells.Torrent.ChannelDuration);

        var analyzer = await AnalyzeSinglePull(
            begin,
            channelEnd + 5_000,
            ApplyBuff(500, CoreSpells.SpiritOfHeroism),
            Instant(begin, DowntimeSpells.Torrent),
            BeginChannel(begin, DowntimeSpells.Torrent));

        var channel = analyzer.Activities.ShouldHaveSingleItem();
        channel.GlobalCooldownEnd.ShouldBeLessThan(begin + Milliseconds(DowntimeSpells.Torrent.GlobalCooldown));
        channel.Finish.ShouldBe(channelEnd);
    }

    [Fact]
    public async Task AChannelWithNoEnd_StopsAtTheNextCast()
    {
        const int begin = 1_000;
        const int next = begin + 1_800;

        var analyzer = await AnalyzeSinglePull(
            begin,
            next + Gcd,
            Instant(begin, DowntimeSpells.Torrent),
            BeginChannel(begin, DowntimeSpells.Torrent),
            Instant(next, DowntimeSpells.Strike));

        analyzer.Activities[0].Finish.ShouldBe(next);
        analyzer.Gaps.ShouldBeEmpty();
    }

    [Fact]
    public async Task AHardCastOpeningAChannelWithAnEnd_IsOneCastAndOneChannel()
    {
        const int begin = 1_000;
        var completion = begin + Milliseconds(DowntimeSpells.Volley.CastDuration);
        var end = completion + 2_500;

        var analyzer = await AnalyzeSinglePull(
            begin,
            end,
            BeginCast(begin, DowntimeSpells.Volley),
            Completion(completion, DowntimeSpells.Volley),
            BeginChannel(completion, DowntimeSpells.Volley),
            EndChannel(end, DowntimeSpells.Volley));

        analyzer.Activities.Select(activity => activity.Kind).ShouldBe([CastActivityKind.Cast, CastActivityKind.Channel]);
        analyzer.Activities[0].Start.ShouldBe(begin);
        analyzer.Activities[0].Finish.ShouldBe(completion);
        analyzer.Activities[0].GlobalCooldownEnd.ShouldBe(begin);
        analyzer.Activities[1].Start.ShouldBe(completion);
        analyzer.Activities[1].Finish.ShouldBe(end);
        analyzer.Activities[1].GlobalCooldownEnd.ShouldBe(completion + Gcd);
        analyzer.ActiveShare.ShouldBe(1);
    }

    [Fact]
    public async Task AHardCastOpeningAChannelWithNoEnd_IsOneCastAndOneChannel()
    {
        const int begin = 1_000;
        var completion = begin + Milliseconds(DowntimeSpells.Volley.CastDuration);
        var channelEnd = completion + Milliseconds(DowntimeSpells.Volley.ChannelDuration);

        var analyzer = await AnalyzeSinglePull(
            begin,
            channelEnd,
            BeginCast(begin, DowntimeSpells.Volley),
            Completion(completion, DowntimeSpells.Volley),
            BeginChannel(completion, DowntimeSpells.Volley));

        analyzer.Activities.Select(activity => activity.Kind).ShouldBe([CastActivityKind.Cast, CastActivityKind.Channel]);
        analyzer.Activities[0].Finish.ShouldBe(completion);
        analyzer.Activities[0].GlobalCooldownEnd.ShouldBe(begin);
        analyzer.Activities[1].Start.ShouldBe(completion);
        analyzer.Activities[1].Finish.ShouldBe(channelEnd);
        analyzer.Activities[1].GlobalCooldownEnd.ShouldBe(completion + Gcd);
        analyzer.ActiveShare.ShouldBe(1);
    }

    [Fact]
    public async Task AReBegunCast_CancelsTheFirstAndLeavesItInactive()
    {
        const int first = 1_000;
        const int second = 1_800;
        const int completion = second + 2_000;

        var analyzer = await AnalyzeSinglePull(
            first,
            completion,
            BeginCast(first, DowntimeSpells.Bolt),
            BeginCast(second, DowntimeSpells.Bolt),
            Completion(completion, DowntimeSpells.Bolt));

        analyzer.Activities.ShouldHaveSingleItem().Start.ShouldBe(second);
        analyzer.Gaps.ShouldHaveSingleItem().ShouldBe(new DowntimeGap(first, second));
    }

    [Fact]
    public async Task ACancelledBeginCastAtTheStreamEnd_HasNoActivity()
    {
        var analyzer = await AnalyzeSinglePull(
            1_000,
            5_000,
            BeginCast(1_000, DowntimeSpells.Bolt));

        analyzer.Activities.ShouldBeEmpty();
        analyzer.ActiveMs.ShouldBe(0);
        analyzer.Gaps.ShouldHaveSingleItem().ShouldBe(new DowntimeGap(1_000, 5_000));
    }

    [Fact]
    public async Task AnAutoAttackDuringACast_NeitherCancelsNorCompletesIt()
    {
        const int begin = 1_000;
        const int completion = begin + 2_000;

        var analyzer = await AnalyzeSinglePull(
            begin,
            completion,
            BeginCast(begin, DowntimeSpells.Bolt),
            Completion(begin + 700, DowntimeSpells.Attack),
            Completion(completion, DowntimeSpells.Bolt));

        var cast = analyzer.Activities.ShouldHaveSingleItem();
        cast.Start.ShouldBe(begin);
        cast.Finish.ShouldBe(completion);
        analyzer.ActiveShare.ShouldBe(1);
    }

    [Fact]
    public async Task AnInstantWithNoGlobalCooldown_IsNotActive()
    {
        var analyzer = await AnalyzeSinglePull(
            1_000,
            10_000,
            Instant(1_000, DowntimeSpells.Strike),
            Instant(5_000, DowntimeSpells.Ward));

        analyzer.Activities.ShouldHaveSingleItem().Ability.Id.ShouldBe(DowntimeSpells.Strike.Id);
        analyzer.Gaps.ShouldHaveSingleItem().ShouldBe(new DowntimeGap(1_000 + Gcd, 10_000));
    }

    [Fact]
    public async Task ACastOfAnAbilityOutsideTheSpellbookAndTheRegistry_IsNotActive()
    {
        var mount = new Spell { Id = 999_999, Name = "Mount" };

        var analyzer = await AnalyzeSinglePull(
            1_000,
            10_000,
            BeginCast(1_000, mount),
            Completion(3_000, mount),
            BeginCast(5_000, mount));

        analyzer.Activities.ShouldBeEmpty();
        analyzer.ActiveMs.ShouldBe(0);
    }

    [Fact]
    public async Task AWeaponAbilityOutsideTheSpellbook_IsActiveForItsGlobalCooldown()
    {
        var globalCooldownMs = Milliseconds(Items.FatedStrike.GlobalCooldown);
        globalCooldownMs.ShouldBeGreaterThan(0);

        var analyzer = await AnalyzeSinglePull(
            1_000,
            10_000,
            Instant(1_000, Items.FatedStrike));

        var activity = analyzer.Activities.ShouldHaveSingleItem();
        activity.Kind.ShouldBe(CastActivityKind.Instant);
        activity.End.ShouldBe(1_000 + globalCooldownMs);
        analyzer.ActiveMs.ShouldBe(globalCooldownMs);
    }

    [Fact]
    public async Task AbilitiesThatHealOrShield_CountAsHealingTime()
    {
        var mendingBloomHot = new Ability { FSLID = 1_000_000 + DowntimeSpells.MendingBloom.Id, Name = DowntimeSpells.MendingBloom.Name };

        var analyzer = await AnalyzeSinglePull(
            1_000,
            1_000 + (Gcd * 4),
            Instant(1_000, DowntimeSpells.Strike),
            Instant(1_000 + Gcd, DowntimeSpells.Mend),
            Heal(1_000 + Gcd, AbilityOf(DowntimeSpells.Mend)),
            Instant(1_000 + (Gcd * 2), DowntimeSpells.MendingBloom),
            Heal(1_000 + (Gcd * 2) + 500, mendingBloomHot),
            Instant(1_000 + (Gcd * 3), DowntimeSpells.Barrier),
            Absorb(1_000 + (Gcd * 3) + 500, AbilityOf(DowntimeSpells.Barrier)));

        analyzer.Activities.Select(activity => activity.Healing).ShouldBe([false, true, true, true]);
        analyzer.HealingActiveMs.ShouldBe(Gcd * 3);
        analyzer.HealingActiveShare.ShouldBe(0.75);
        analyzer.HealingSegments.ShouldHaveSingleItem().ShouldBe(new ActiveSegment(1_000 + Gcd, 1_000 + (Gcd * 4)));
    }

    [Fact]
    public async Task EachPullIsMeasuredAlone_AndCastsBetweenPullsBelongToNone()
    {
        var pulls = new List<DungeonPull>
        {
            new(Id: 1, EncounterId: 0, Kill: null, StartTime: 1_000, EndTime: 5_000, Name: "First", EnemyNpcs: null),
            new(Id: 2, EncounterId: 0, Kill: null, StartTime: 8_000, EndTime: 12_000, Name: "Second", EnemyNpcs: null),
        };

        var parser = await Analyze(
            Dungeon(20_000, pulls),
            Instant(1_000, DowntimeSpells.Strike),
            Instant(4_000, DowntimeSpells.Strike),
            Instant(6_000, DowntimeSpells.Strike),
            Instant(8_000, DowntimeSpells.Strike));

        parser.DowntimeAnalyzers.Count.ShouldBe(2);
        var first = parser.DowntimeAnalyzers[0].Analyzer;
        var second = parser.DowntimeAnalyzers[1].Analyzer;

        first.Activities.Select(activity => activity.Start).ShouldBe([1_000, 4_000]);
        first.ActiveMs.ShouldBe(Gcd + 1_000);
        first.Gaps.ShouldHaveSingleItem().ShouldBe(new DowntimeGap(1_000 + Gcd, 4_000));

        second.Activities.ShouldHaveSingleItem().Start.ShouldBe(8_000);
        second.Gaps.ShouldHaveSingleItem().ShouldBe(new DowntimeGap(8_000 + Gcd, 12_000));
    }

    [Fact]
    public async Task ASpanRunningPastThePullEnd_IsClampedToThePull()
    {
        var analyzer = await AnalyzeSinglePull(
            1_000,
            2_000,
            Instant(1_000, DowntimeSpells.Strike));

        analyzer.ActiveSegments.ShouldHaveSingleItem().ShouldBe(new ActiveSegment(1_000, 2_000));
        analyzer.ActiveShare.ShouldBe(1);
    }

    private static int Milliseconds(double? seconds) => (int)Math.Round(seconds!.Value * 1000);

    private static Ability AbilityOf(Spell spell) => new() { FSLID = spell.FSLID, Name = spell.Name };

    private static CastEvent Instant(int timestamp, Spell spell) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = EnemyId,
        Activation = true,
        Ability = AbilityOf(spell),
    };

    private static CastEvent Completion(int timestamp, Spell spell) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = EnemyId,
        Ability = AbilityOf(spell),
    };

    private static BeginCastEvent BeginCast(int timestamp, Spell spell) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        Ability = AbilityOf(spell),
    };

    private static BeginChannelEvent BeginChannel(int timestamp, Spell spell) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = EnemyId,
        Ability = AbilityOf(spell),
    };

    private static EndChannelEvent EndChannel(int timestamp, Spell spell) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        Ability = AbilityOf(spell),
    };

    private static ApplyBuffEvent ApplyBuff(int timestamp, Spell spell) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = PlayerId,
        Ability = AbilityOf(spell),
    };

    private static HealEvent Heal(int timestamp, Ability ability) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = AllyId,
        Ability = ability,
        Amount = 1_000,
    };

    private static AbsorbedEvent Absorb(int timestamp, Ability ability) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = AllyId,
        Ability = ability,
        Amount = 1_000,
    };

    private static ReportDungeon Dungeon(int endTime, List<DungeonPull> pulls) => new(
        Id: 0, Name: "Dungeon", EncounterId: 0, Kill: true,
        StartTime: 0, EndTime: endTime, Difficulty: null,
        FriendlyPlayers: null, CompletionPercentage: null, InProgress: false,
        DungeonPulls: pulls);

    private static async Task<DowntimeAnalyzer> AnalyzeSinglePull(int pullStart, int pullEnd, params Event[] events)
    {
        var pulls = new List<DungeonPull>
        {
            new(Id: 1, EncounterId: 0, Kill: null, StartTime: pullStart, EndTime: pullEnd, Name: "Pull", EnemyNpcs: null),
        };

        var parser = await Analyze(Dungeon(pullEnd + 10_000, pulls), events);
        return parser.DowntimeAnalyzers.ShouldHaveSingleItem().Analyzer;
    }

    private static async Task<DowntimeTestCombatLogParser> Analyze(ReportDungeon dungeon, params Event[] events)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreAnalysisServices();
        services.AddCoreAnalysis();
        services.AddDowntimeTestAnalysis();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var parser = scope.ServiceProvider.GetRequiredService<DowntimeTestCombatLogParser>();
        await parser.Analyze([.. events], PlayerId, dungeon);
        return parser;
    }
}

[AddModule<DowntimeTestAbilities>]
public sealed partial class DowntimeTestCombatLogParser : CombatLogParser { }

public sealed class DowntimeTestAbilities : Abilities
{
    public override IEnumerable<SpellbookAbility> Spellbook() =>
    [
        new() { PrimarySpell = DowntimeSpells.Strike, Category = SpellCategory.Rotational },
        new() { PrimarySpell = DowntimeSpells.Bolt, Category = SpellCategory.Rotational },
        new() { PrimarySpell = DowntimeSpells.Torrent, Category = SpellCategory.Rotational },
        new() { PrimarySpell = DowntimeSpells.Volley, Category = SpellCategory.Rotational },
        new() { PrimarySpell = DowntimeSpells.Mend, Category = SpellCategory.Healing },
        new() { PrimarySpell = DowntimeSpells.MendingBloom, Category = SpellCategory.Healing },
        new() { PrimarySpell = DowntimeSpells.Barrier, Category = SpellCategory.Healing },
        new() { PrimarySpell = DowntimeSpells.Ward, Category = SpellCategory.Defensive },
        new() { PrimarySpell = DowntimeSpells.Attack, Category = SpellCategory.Hidden },
    ];
}

public static class DowntimeSpells
{
    public static readonly Spell Strike = new() { Id = 101, Name = "Strike", GlobalCooldown = 1.5 };
    public static readonly Spell Bolt = new() { Id = 102, Name = "Bolt", CastDuration = 2.0, GlobalCooldown = 1.5 };
    public static readonly Spell Torrent = new() { Id = 103, Name = "Torrent", ChannelDuration = 2.0, GlobalCooldown = 1.5, GlobalCooldownScalesWithHaste = true };
    public static readonly Spell Mend = new() { Id = 104, Name = "Mend", GlobalCooldown = 1.5 };
    public static readonly Spell MendingBloom = new() { Id = 105, Name = "Mending Bloom", GlobalCooldown = 1.5 };
    public static readonly Spell Barrier = new() { Id = 106, Name = "Barrier", GlobalCooldown = 1.5 };
    public static readonly Spell Ward = new() { Id = 107, Name = "Ward" };
    public static readonly Spell Attack = new() { Id = 108, Name = "Attack" };
    public static readonly Spell Volley = new() { Id = 109, Name = "Volley", CastDuration = 1.0, ChannelDuration = 2.0, GlobalCooldown = 1.5 };
}
