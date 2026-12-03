using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common;
using FellowshipAnalyzer.Core.Common.Items;
using FellowshipAnalyzer.Core.Common.Spells;
using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Core.FellowshipLogs;
using FellowshipAnalyzer.Core.UI;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using Xunit;

using RimeSpells = FellowshipAnalyzer.Core.Common.Spells.Rime.Spells;
using TariqSpells = FellowshipAnalyzer.Core.Common.Spells.Tariq.Spells;

namespace FellowshipAnalyzer.Core.Tests.Analysis;

/// <summary>
/// Tests for <see cref="GloriousPurposeAnalyzer"/>: the Cooldown Recovery window (a modifier of 3, 3× for an
/// ability whose time rate scales off Cooldown Recovery) is opened by the Glorious Purpose buff, closed by
/// the logged <see cref="RemoveBuffEvent"/> or ended by the dungeon, left unchanged by a refresh inside it,
/// and the bonus cooldown recovery it grants is attributed per ability.
/// </summary>
public sealed partial class GloriousPurposeAnalyzerTests
{
    private const int PlayerId = 7;
    private const int BigCdId = 500;
    private const int BigCdSeconds = 30;
    private const int HasteBuffId = 8886;
    private const double BuffHaste = 0.30;

    private static readonly ReportDungeon TestDungeon =
        new(Id: 0, Name: "", EncounterId: 0, Kill: null,
            StartTime: 0, EndTime: 60_000, Difficulty: null,
            FriendlyPlayers: null, CompletionPercentage: null);

    [Fact]
    public async Task FullWindow_AttributesBonusRecoveryToOnCooldownAbility()
    {
        var analyzer = await Analyze(
        [
            Cast(1000, BigCdId),
            ApplyBuff(5000),
            RemoveBuff(11_000),
            Filler(20_000),
        ]);

        var recovery = Assert.Single(analyzer.RecoveryByAbility);
        Assert.Equal(BigCdId, recovery.SpellId);
        Assert.InRange(recovery.RecoveredMs, 11_500, 12_500);
        Assert.Equal(analyzer.TotalRecoveredMs, recovery.RecoveredMs);
    }

    [Fact]
    public async Task AbilityComingOffCooldownMidWindow_OnlyCreditsTimeSpentOnCooldown()
    {
        var analyzer = await Analyze(
        [
            Cast(1000, BigCdId),
            ApplyBuff(27_000),
            RemoveBuff(33_000),
            Filler(40_000),
        ]);

        var recovery = Assert.Single(analyzer.RecoveryByAbility);
        Assert.InRange(recovery.RecoveredMs, 2_400, 2_900);
    }

    [Fact]
    public async Task RemoveBuff_CancelsWindowEarly_GrantsLessRecovery()
    {
        var analyzer = await Analyze(
        [
            Cast(1000, BigCdId),
            ApplyBuff(5000),
            RemoveBuff(6000),
            Filler(20_000),
        ]);

        var recovery = Assert.Single(analyzer.RecoveryByAbility);
        Assert.InRange(recovery.RecoveredMs, 1_800, 2_200);
    }

    [Fact]
    public async Task RefreshInOpenWindow_ChangesNothing()
    {
        var analyzer = await Analyze(
        [
            Cast(1000, BigCdId),
            ApplyBuff(5000),
            RefreshBuff(8000),
            RemoveBuff(14_000),
            Filler(30_000),
        ]);

        var window = Assert.Single(analyzer.Windows);
        Assert.Equal(5000, window.BeginTimestamp);
        Assert.Equal(14_000, window.EndTimestamp);

        var recovery = Assert.Single(analyzer.RecoveryByAbility);
        Assert.InRange(recovery.RecoveredMs, 17_000, 17_600);
    }

    [Fact]
    public async Task RefreshAfterLoggedRemoval_OpensAnotherWindow()
    {
        var analyzer = await Analyze(
        [
            ApplyBuff(5000),
            RemoveBuff(11_000),
            RefreshBuff(30_000),
            RemoveBuff(36_000),
            Filler(50_000),
        ]);

        Assert.Collection(
            analyzer.Windows,
            first =>
            {
                Assert.Equal(5000, first.BeginTimestamp);
                Assert.Equal(11_000, first.EndTimestamp);
            },
            second =>
            {
                Assert.Equal(30_000, second.BeginTimestamp);
                Assert.Equal(36_000, second.EndTimestamp);
            });
    }

    [Fact]
    public async Task LoggedDuration_DoesNotEndTheWindow()
    {
        var analyzer = await Analyze([ApplyBuff(10_000, duration: 9000), Filler(30_000)]);

        var window = Assert.Single(analyzer.Windows);
        Assert.Equal(10_000, window.BeginTimestamp);
        Assert.Equal(TestDungeon.EndTime, window.EndTimestamp);
    }

    [Fact]
    public async Task Buff_AddsTheExportCooldownRecoveryOfThreeToThePool()
    {
        var parser = await AnalyzeParser([ApplyBuff(10_000), Filler(11_000)]);

        var added = Assert.Single(parser.Events.OfType<ChangeCooldownModifierEvent>(), e => e.Added && e.Pool == CooldownPool.CooldownRecovery);
        Assert.Equal(3.0, added.Modifier.Value, precision: 6);
    }

    [Fact]
    public async Task NoLoggedRemoval_EndsTheWindowAtTheDungeonEnd()
    {
        var analyzer = await Analyze(
        [
            Cast(1000, BigCdId),
            ApplyBuff(5000),
            Filler(20_000),
        ]);

        var window = Assert.Single(analyzer.Windows);
        Assert.Equal(5000, window.BeginTimestamp);
        Assert.Equal(TestDungeon.EndTime, window.EndTimestamp);
        Assert.Equal(TestDungeon.EndTime - 5000, analyzer.TotalUptimeMs);

        var recovery = Assert.Single(analyzer.RecoveryByAbility);
        Assert.Equal(BigCdId, recovery.SpellId);
        Assert.InRange(recovery.RecoveredMs, 17_000, 17_600);
        Assert.Equal(recovery.RecoveredMs, analyzer.TotalRecoveredMs);
    }

    [Fact]
    public async Task RefreshWithLoggedDuration_InOpenWindow_ChangesNothing()
    {
        var analyzer = await Analyze(
        [
            ApplyBuff(10_000, duration: 6000),
            RefreshBuff(14_000, duration: 6000),
            Filler(30_000),
        ]);

        var window = Assert.Single(analyzer.Windows);
        Assert.Equal(10_000, window.BeginTimestamp);
        Assert.Equal(TestDungeon.EndTime, window.EndTimestamp);
    }

    [Fact]
    public async Task LoggedRemoval_ClosesTheWindowAtItsTimestamp()
    {
        var analyzer = await Analyze(
        [
            ApplyBuff(10_000, duration: 6000),
            RemoveBuff(12_000),
            Filler(30_000),
        ]);

        var window = Assert.Single(analyzer.Windows);
        Assert.Equal(10_000, window.BeginTimestamp);
        Assert.Equal(12_000, window.EndTimestamp);
    }

    [Fact]
    public async Task RepeatedApplies_DoNotCompound()
    {
        var analyzer = await Analyze(
        [
            Cast(1000, BigCdId),
            ApplyBuff(5000),
            ApplyBuff(5000),
            RemoveBuff(11_000),
            Filler(30_000),
        ]);

        var recovery = Assert.Single(analyzer.RecoveryByAbility);
        Assert.InRange(recovery.RecoveredMs, 11_500, 12_500);
    }

    [Fact]
    public async Task NoAbilitiesOnCooldown_GrantsNoRecovery()
    {
        var analyzer = await Analyze(
        [
            ApplyBuff(5000),
            Filler(20_000),
        ]);

        Assert.Empty(analyzer.RecoveryByAbility);
        Assert.Equal(0, analyzer.TotalRecoveredMs);
    }

    [Fact]
    public async Task LoggedRemoval_RemovesTheModifierAtItsTimestamp()
    {
        var parser = await AnalyzeParser(
        [
            Cast(1000, BigCdId),
            ApplyBuff(5000),
            RemoveBuff(11_000),
            Filler(20_000),
        ]);

        var removal = parser.Events.OfType<ChangeCooldownModifierEvent>().Single(e => !e.Added);
        Assert.Equal(11_000, removal.Timestamp);
    }

    [Fact]
    public async Task NoLoggedRemoval_FabricatesNoRemoval()
    {
        var parser = await AnalyzeParser(
        [
            Cast(1000, BigCdId),
            ApplyBuff(5000),
            Filler(20_000),
        ]);

        Assert.DoesNotContain(parser.Events.OfType<RemoveBuffEvent>(), e => e.Fabricated == true);
        Assert.DoesNotContain(parser.Events.OfType<ChangeCooldownModifierEvent>(), e => !e.Added);
    }

    [Fact]
    public async Task DuringTheBuff_AnAbilityScalingOffCooldownRecoveryRecoversAtThreeTimes_AndFatedStrikeAtTheNormalRate()
    {
        var parser = await AnalyzeParser(
        [
            Cast(1000, Items.FatedStrike.FSLID),
            ApplyBuff(5000),
            Filler(6000),
        ]);

        var rates = parser.GetModule<RateProbe>()!.Rates;
        Assert.Equal(3.0, rates[(6000, BigCdId)], precision: 6);
        Assert.Equal(1.0, rates[(6000, Items.FatedStrike.FSLID)], precision: 6);
        Assert.Empty(parser.GetModule<GloriousPurposeAnalyzer>()!.RecoveryByAbility);
    }

    /// <summary>
    /// An ability whose duration scales off Haste and whose time rate scales off Cooldown Recovery recharges
    /// in a third of the time inside the buff that it takes outside it at the same Haste.
    /// </summary>
    [Fact]
    public async Task DuringTheBuff_ADurationHasteAbility_RechargesThreeTimesAsFastAsOutsideItAtTheSameHaste()
    {
        var cullingStrike = TariqSpells.CullingStrike;
        Assert.True(cullingStrike.CooldownScaling is { DurationHaste: true, TimeRateCooldownRecovery: true }, "Culling Strike no longer scales its duration off Haste and its time rate off Cooldown Recovery.");
        Assert.NotNull(cullingStrike.Cooldown);

        var castTimestamp = 4000;
        var parser = await AnalyzeParser(
        [
            HasteBuff(500),
            Filler(1000),
            ApplyBuff(2000),
            Filler(3000),
            Cast(castTimestamp, cullingStrike.FSLID),
        ]);

        var haste = parser.GetModule<Haste>()!.Current;
        Assert.True(haste > 0, $"expected the haste buff to apply, got {haste}");

        var probe = parser.GetModule<RateProbe>()!;
        var outside = probe.Recharges[(1000, cullingStrike.FSLID)];
        var inside = probe.Recharges[(3000, cullingStrike.FSLID)];

        Assert.Equal((int)Math.Round(cullingStrike.Cooldown!.Value * 1000 / (1 + haste), MidpointRounding.AwayFromZero), outside);
        Assert.InRange(inside, (outside / 3.0) - 1, (outside / 3.0) + 1);

        var begin = Assert.Single(
            parser.Events.OfType<UpdateSpellUsableEvent>(),
            e => e.UpdateType == UpdateSpellUsableType.BeginCooldown && e.Ability.FSLID == cullingStrike.FSLID);
        Assert.InRange(begin.ExpectedRechargeTimestamp, castTimestamp + inside - 1, castTimestamp + inside + 1);
    }

    /// <summary>
    /// An ability whose time rate scales off both Haste and Cooldown Recovery recovers at
    /// Cooldown Recovery plus Haste: the two add, and do not multiply.
    /// </summary>
    [Fact]
    public async Task DuringTheBuff_AChargeAbilityWithTimeRateHaste_RecoversAtThreePlusHaste()
    {
        var coldSnap = RimeSpells.ColdSnap;
        Assert.True(coldSnap.CooldownScaling is { TimeRateHaste: true, TimeRateCooldownRecovery: true }, "Cold Snap no longer scales its time rate off Haste and Cooldown Recovery.");

        var parser = await AnalyzeParser(
        [
            HasteBuff(500),
            Filler(1000),
            ApplyBuff(2000),
            Filler(3000),
        ]);

        var haste = parser.GetModule<Haste>()!.Current;
        Assert.True(haste > 0, $"expected the haste buff to apply, got {haste}");

        var rates = parser.GetModule<RateProbe>()!.Rates;
        var outside = rates[(1000, coldSnap.FSLID)];
        var inside = rates[(3000, coldSnap.FSLID)];

        Assert.Equal(1 + haste, outside, precision: 6);
        Assert.Equal(3 + haste, inside, precision: 6);
        Assert.True(inside < 3 * (1 + haste));
    }

    [Fact]
    public async Task FatedStrikeCasts_AreCounted()
    {
        var analyzer = await Analyze(
        [
            Cast(1000, Items.FatedStrike.FSLID),
            ApplyBuff(1000),
            Cast(70_000, Items.FatedStrike.FSLID),
        ]);

        Assert.Equal(2, analyzer.Activations);
    }

    [Fact]
    public async Task NoActivationsOrWindows_ContributesNoStatisticsCard()
    {
        var analyzer = await Analyze([Cast(1000, BigCdId)]);

        Assert.Equal(0, analyzer.Activations);
        Assert.Empty(analyzer.Windows);
        Assert.Null(analyzer.Statistic);
    }

    /// <summary>
    /// A cast with no accompanying buff events still evidences the weapon, so the card is contributed
    /// on the activation alone.
    /// </summary>
    [Fact]
    public async Task ActivationWithNoBuffEvents_ContributesTheStatisticsCard()
    {
        var analyzer = await Analyze([Cast(1000, Items.FatedStrike.FSLID)]);

        Assert.Equal(1, analyzer.Activations);
        Assert.Empty(analyzer.Windows);
        Assert.NotNull(analyzer.Statistic);
    }

    [Fact]
    public async Task WindowWithNoActivation_ContributesTheStatisticsCard()
    {
        var analyzer = await Analyze(
        [
            Cast(1000, BigCdId),
            ApplyBuff(5000),
            Filler(20_000),
        ]);

        Assert.Single(analyzer.Windows);
        Assert.NotNull(analyzer.Statistic);
        Assert.Equal(StatisticCategory.Items, analyzer.StatisticCategory);
    }

    private static async Task<GloriousPurposeAnalyzer> Analyze(List<Event> events) =>
        (await AnalyzeParser(events)).GetModule<GloriousPurposeAnalyzer>()!;

    private static async Task<TestParser> AnalyzeParser(List<Event> events)
    {
        var emitter = new EventEmitter(NullLogger<EventEmitter>.Instance);
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(ILogger<EventEmitter>)).Returns(NullLogger<EventEmitter>.Instance);

        Type[] moduleTypes =
        [
            typeof(TestAbilities),
            typeof(DebugAnnotations),
            typeof(StatTracker),
            typeof(HasteBuffRegistrar),
            typeof(Combatants),
            typeof(Haste),
            typeof(SpellUsable),
            typeof(GloriousPurposeAnalyzer),
            typeof(RateProbe),
        ];

        var parser = new TestParser(emitter, provider, moduleTypes);
        await parser.Analyze(events, PlayerId, dungeon: TestDungeon);
        return parser;
    }

    private static CastEvent Cast(int timestamp, int spellId) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = 11,
        Ability = new Ability { FSLID = spellId, Name = $"Spell {spellId}" },
        Channel = new EndChannelEvent(),
    };

    private static ApplyBuffEvent ApplyBuff(int timestamp, int? duration = null) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = PlayerId,
        Ability = new Ability { FSLID = Items.GloriousPurpose.FSLID, Name = "Glorious Purpose" },
        Duration = duration,
    };

    private static RefreshBuffEvent RefreshBuff(int timestamp, int? duration = null) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = PlayerId,
        Ability = new Ability { FSLID = Items.GloriousPurpose.FSLID, Name = "Glorious Purpose" },
        Duration = duration,
    };

    private static RemoveBuffEvent RemoveBuff(int timestamp) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = PlayerId,
        Ability = new Ability { FSLID = Items.GloriousPurpose.FSLID, Name = "Glorious Purpose" },
    };

    private static ApplyBuffEvent HasteBuff(int timestamp) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = PlayerId,
        Ability = new Ability { FSLID = HasteBuffId, Name = "Haste Buff" },
    };

    private static ApplyBuffEvent Filler(int timestamp) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = PlayerId,
        Ability = new Ability { FSLID = 9999, Name = "Filler" },
    };

    private sealed class TestParser(EventEmitter emitter, IServiceProvider provider, Type[] moduleTypes)
        : CombatLogParser(emitter, provider)
    {
        protected override Type[] GetModuleTypes() => moduleTypes;

        protected override object? CreateInstance(Type type)
        {
            if (type == typeof(TestAbilities)) return new TestAbilities();
            if (type == typeof(HasteBuffRegistrar))
                return new HasteBuffRegistrar((StatTracker)ResolveAnalysisModule(typeof(StatTracker)));
            if (type == typeof(RateProbe))
                return new RateProbe
                {
                    RateOf = id => GetModule<SpellUsable>()!.EffectiveRate(id),
                    RechargeOf = id => GetModule<SpellUsable>()!.RechargeDuration(id),
                };
            return base.CreateInstance(type);
        }
    }

    private sealed class TestAbilities : Abilities
    {
        public override IEnumerable<SpellbookAbility> Spellbook() =>
        [
            new SpellbookAbility
            {
                PrimarySpell = new Spell
                {
                    Id = BigCdId,
                    Name = "Big Cooldown",
                    Cooldown = (double)BigCdSeconds,
                    CooldownScaling = new() { DurationCooldownReduction = true, TimeRateCooldownRecovery = true },
                },
                Category = SpellCategory.Cooldowns,
            },
            new SpellbookAbility { PrimarySpell = Items.FatedStrike, Category = SpellCategory.Cooldowns },
            new SpellbookAbility { PrimarySpell = TariqSpells.CullingStrike, Category = SpellCategory.Rotational },
            new SpellbookAbility { PrimarySpell = RimeSpells.ColdSnap, Category = SpellCategory.Rotational },
        ];
    }

    private sealed class HasteBuffRegistrar : Module
    {
        public HasteBuffRegistrar(StatTracker statTracker) =>
            statTracker.AddPercentageBuff(HasteBuffId, new StatPercentageBuff { Haste = BuffHaste });
    }

    private sealed partial class RateProbe : Analyzer
    {
        public required Func<int, double> RateOf { get; init; }

        public required Func<int, int> RechargeOf { get; init; }

        public Dictionary<(int Timestamp, int SpellId), double> Rates { get; } = [];

        public Dictionary<(int Timestamp, int SpellId), int> Recharges { get; } = [];

        [On<ApplyBuffEvent>(By = Actor.Player)]
        private void OnBuff(ApplyBuffEvent e)
        {
            Rates[(e.Timestamp, BigCdId)] = RateOf(BigCdId);
            Rates[(e.Timestamp, Items.FatedStrike.FSLID)] = RateOf(Items.FatedStrike.FSLID);
            Rates[(e.Timestamp, TariqSpells.CullingStrike.FSLID)] = RateOf(TariqSpells.CullingStrike.FSLID);
            Rates[(e.Timestamp, RimeSpells.ColdSnap.FSLID)] = RateOf(RimeSpells.ColdSnap.FSLID);
            Recharges[(e.Timestamp, TariqSpells.CullingStrike.FSLID)] = RechargeOf(TariqSpells.CullingStrike.FSLID);
        }
    }
}
