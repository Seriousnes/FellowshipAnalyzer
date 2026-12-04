using FellowshipAnalyzer.Core;
using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common.Spells.Aeona;
using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Core.FellowshipLogs;
using FellowshipAnalyzer.Core.Game;
using FellowshipAnalyzer.Heroes.Aeona.Analysis;
using FellowshipAnalyzer.Heroes.Aeona.Modules;

using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using Xunit;

using AeonaTalents = FellowshipAnalyzer.Core.Common.Spells.AeonaTalents;

namespace FellowshipAnalyzer.Heroes.Aeona.Tests.Analysis;

public sealed class TemporalBarrageAnalyzerTests
{
    private const int PlayerId = 7;
    private const int TankId = 90;
    private const int AllyId = 91;
    private const int EnemyId = 82;
    private const int DungeonEndTime = 60_000;
    private const long TankMaxHitPoints = 36_268;

    [Fact]
    public async Task Channels_TakeTheBoltsBetweenOneChannelStartAndTheNext()
    {
        var analyzer = await Track(
            BeginChannel(1_000),
            BarrageDamage(1_200, 500),
            BarrageDamage(1_500, 600),
            BeginChannel(5_000),
            BarrageDamage(5_200, 700));

        analyzer.Channels.Count.ShouldBe(2);
        analyzer.Channels[0].Bolts.ShouldBe(2);
        analyzer.Channels[0].Damage.ShouldBe(1_100);
        analyzer.Channels[1].Bolts.ShouldBe(1);
        analyzer.Channels[1].Damage.ShouldBe(700);
        analyzer.TotalDamage.ShouldBe(1_800);
        analyzer.TotalBolts.ShouldBe(3);
    }

    [Fact]
    public async Task Bolts_CountOnceWhenDamageAndHealShareTheInstant()
    {
        var analyzer = await Track(
            BeginChannel(1_000),
            BarrageDamage(1_200, 500),
            BarrageHeal(1_200, TankId, 500),
            BarrageDamage(1_500, 600),
            BarrageHeal(1_500, TankId, 600));

        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.Bolts.ShouldBe(2);
        channel.BoltTimestamps.ShouldBe([1_200, 1_500]);
    }

    [Fact]
    public async Task ChannelEnd_FallsBackToTheLastBoltWithNoReportedEnd()
    {
        var analyzer = await Track(BeginChannel(1_000), BarrageDamage(1_200, 500), BarrageDamage(1_500, 600));

        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.End.ShouldBe(1_500);
        channel.DurationMs.ShouldBe(500);
    }

    [Fact]
    public async Task ChannelEnd_UsesTheReportedEndWhenOneExists()
    {
        var analyzer = await Track(BeginChannel(1_000), BarrageDamage(1_200, 500), EndChannel(3_000));

        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.End.ShouldBe(3_000);
    }

    [Fact]
    public async Task ChannelEnd_KeepsTheLastBoltWhenItStrikesAfterTheReportedEnd()
    {
        var analyzer = await Track(
            BeginChannel(1_000),
            BarrageDamage(1_200, 500),
            EndChannel(2_000),
            BarrageDamage(2_400, 600));

        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.End.ShouldBe(2_400);
        channel.Bolts.ShouldBe(2);
        channel.Damage.ShouldBe(1_100);
    }

    [Fact]
    public async Task ChannelEnd_FallsBackToTheStartWhenTheChannelProducedNoBolt()
    {
        var analyzer = await Track(BeginChannel(1_000));

        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.End.ShouldBe(1_000);
        channel.DurationMs.ShouldBe(0);
    }

    [Fact]
    public async Task Target_ReadsEnemyFromTheBoltsThatDamaged()
    {
        var analyzer = await Track(
            BeginChannel(1_000),
            BarrageDamage(1_200, 500),
            BarrageHeal(1_200, TankId, 500));

        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.Target.ShouldBe(BarrageTarget.Enemy);
        channel.DamageTargets.ShouldBe([EnemyId]);
        channel.HealTargets.ShouldBe([TankId]);
        analyzer.EnemyChannels.ShouldBe(1);
        analyzer.AllyChannels.ShouldBe(0);
    }

    [Fact]
    public async Task Target_ReadsAllyWhenNoBoltDamaged()
    {
        var analyzer = await Track(BeginChannel(1_000), BarrageHeal(1_200, TankId, 500), BarrageHeal(1_500, TankId, 600));

        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.Target.ShouldBe(BarrageTarget.Ally);
        channel.PrimaryHealTargetId.ShouldBe(TankId);
        analyzer.AllyChannels.ShouldBe(1);
    }

    [Fact]
    public async Task Target_IsUnknownWhenTheChannelProducedNoBolt()
    {
        var analyzer = await Track(BeginChannel(1_000));

        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.Bolts.ShouldBe(0);
        channel.Target.ShouldBe(BarrageTarget.Unknown);
        channel.PrimaryHealTargetId.ShouldBeNull();
    }

    [Fact]
    public async Task Healing_SplitsEffectiveFromOverheal()
    {
        var analyzer = await Track(
            BeginChannel(1_000),
            BarrageHeal(1_200, TankId, 400, overheal: 100),
            BarrageHeal(1_500, TankId, 400, overheal: 100));

        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.HealEffective.ShouldBe(800);
        channel.Overheal.ShouldBe(200);
        channel.HealTotal.ShouldBe(1_000);
        analyzer.DirectHealEffective.ShouldBe(800);
        analyzer.DirectOverheal.ShouldBe(200);
    }

    [Fact]
    public async Task Healing_OnAnEnemyChannelIsRelayHealing()
    {
        var analyzer = await Track(
            BeginChannel(1_000),
            BarrageDamage(1_200, 500),
            BarrageHeal(1_200, TankId, 400, overheal: 100),
            BarrageDamage(1_500, 600),
            BarrageHeal(1_500, TankId, 600));

        analyzer.RelayHealEffective.ShouldBe(1_000);
        analyzer.RelayOverheal.ShouldBe(100);
        analyzer.DirectHealEffective.ShouldBe(0);
        analyzer.DirectOverheal.ShouldBe(0);
    }

    [Fact]
    public async Task Healing_OnAnAllyChannelIsDirectHealing()
    {
        var analyzer = await Track(
            BeginChannel(1_000),
            BarrageHeal(1_200, TankId, 500),
            BarrageHeal(1_500, TankId, 600));

        analyzer.DirectHealEffective.ShouldBe(1_100);
        analyzer.RelayHealEffective.ShouldBe(0);
        analyzer.RelayOverheal.ShouldBe(0);
    }

    [Fact]
    public async Task Averages_DivideByTheChannelsAimedAtEachTarget()
    {
        var analyzer = await Track(
            BeginChannel(1_000),
            BarrageDamage(1_200, 500),
            BarrageHeal(1_200, TankId, 500),
            BeginChannel(5_000),
            BarrageDamage(5_200, 700),
            BarrageHeal(5_200, TankId, 300),
            BeginChannel(10_000),
            BarrageHeal(10_200, TankId, 900),
            BeginChannel(15_000));

        analyzer.EnemyChannels.ShouldBe(2);
        analyzer.AllyChannels.ShouldBe(1);
        analyzer.AverageDamage.ShouldBe(600);
        analyzer.AverageRelayHealEffective.ShouldBe(400);
        analyzer.AverageDirectHealEffective.ShouldBe(900);
    }

    [Fact]
    public async Task Averages_AreZeroWithNoChannelAimedAtTheTarget()
    {
        var analyzer = await Track(BeginChannel(1_000));

        analyzer.AverageDamage.ShouldBe(0);
        analyzer.AverageRelayHealEffective.ShouldBe(0);
        analyzer.AverageDirectHealEffective.ShouldBe(0);
        analyzer.AverageDamageUnderFleetingHour.ShouldBe(0);
        analyzer.Statistic.ShouldBeNull();
    }

    [Fact]
    public async Task AverageDamageUnderFleetingHour_DividesByTheEnemyChannelsStartedDuringIt()
    {
        var analyzer = await Track(
            [AeonaTalents.ParadoxicalTwist],
            BeginChannel(1_000),
            BarrageDamage(1_200, 500),
            FleetingHourApply(4_000),
            BeginChannel(5_000),
            BarrageDamage(5_200, 700),
            BeginChannel(8_000),
            BarrageHeal(8_200, TankId, 900),
            BeginChannel(11_000),
            BarrageDamage(11_200, 900),
            FleetingHourRemove(14_000));

        analyzer.ChannelsUnderFleetingHour.ShouldBe(3);
        analyzer.EnemyChannelsUnderFleetingHour.ShouldBe(2);
        analyzer.DamageUnderFleetingHour.ShouldBe(1_600);
        analyzer.AverageDamageUnderFleetingHour.ShouldBe(800);
    }

    [Fact]
    public async Task StaggerCleared_IsThreePercentOfTheAllysStaggerBeforeEachBolt()
    {
        var analyzer = await Track(
            [AeonaTalents.ParadoxicalTwist],
            FleetingHourApply(800),
            EchoesOfRuinHeal(900, TankId, rawStagger: 500_000),
            BeginChannel(1_000),
            BarrageHeal(1_200, TankId, 400, rawStagger: 400_000),
            BarrageHeal(1_500, TankId, 400, rawStagger: 300_000),
            FleetingHourRemove(5_000));

        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.Target.ShouldBe(BarrageTarget.Ally);
        channel.StaggerCleared.ShouldBe(270);
        analyzer.StaggerCleared.ShouldBe(270);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StaggerCleared_CountsEachOfTwoBarrageHealsAtOneTimestamp(bool tankFirst)
    {
        var tankHeal = BarrageHeal(1_200, TankId, 400, rawStagger: 400_000);
        var allyHeal = BarrageHeal(1_200, AllyId, 400, rawStagger: 200_000);

        var analyzer = await Track(
            [AeonaTalents.ParadoxicalTwist],
            FleetingHourApply(800),
            EchoesOfRuinHeal(900, TankId, rawStagger: 500_000),
            EchoesOfRuinHeal(900, AllyId, rawStagger: 300_000),
            BeginChannel(1_000),
            tankFirst ? tankHeal : allyHeal,
            tankFirst ? allyHeal : tankHeal,
            FleetingHourRemove(5_000));

        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.PrimaryHealTargetId.ShouldBe(tankFirst ? TankId : AllyId);
        channel.StaggerCleared.ShouldBe(tankFirst ? 150 : 90);
    }

    [Fact]
    public async Task StaggerCleared_IsAbsentWithoutParadoxicalTwist()
    {
        var analyzer = await Track(
            FleetingHourApply(800),
            EchoesOfRuinHeal(900, TankId, rawStagger: 500_000),
            BeginChannel(1_000),
            BarrageHeal(1_200, TankId, 400, rawStagger: 400_000),
            BarrageHeal(1_500, TankId, 400, rawStagger: 300_000),
            FleetingHourRemove(5_000));

        analyzer.Channels.ShouldHaveSingleItem().StaggerCleared.ShouldBeNull();
        analyzer.StaggerCleared.ShouldBe(0);
    }

    [Fact]
    public async Task StaggerCleared_IsAbsentWhenNoBoltStruckUnderFleetingHour()
    {
        var analyzer = await Track(
            [AeonaTalents.ParadoxicalTwist],
            EchoesOfRuinHeal(900, TankId, rawStagger: 500_000),
            BeginChannel(1_000),
            BarrageHeal(1_200, TankId, 400, rawStagger: 400_000),
            BarrageHeal(1_500, TankId, 400, rawStagger: 300_000));

        analyzer.Channels.ShouldHaveSingleItem().StaggerCleared.ShouldBeNull();
    }

    [Fact]
    public async Task StaggerCleared_SkipsABoltWithNoStaggerAmountBeforeIt()
    {
        var analyzer = await Track(
            [AeonaTalents.ParadoxicalTwist],
            FleetingHourApply(800),
            BeginChannel(1_000),
            BarrageHeal(1_200, TankId, 400, rawStagger: 400_000),
            BarrageHeal(1_500, TankId, 400, rawStagger: 300_000),
            FleetingHourRemove(5_000));

        analyzer.Channels.ShouldHaveSingleItem().StaggerCleared.ShouldBe(120);
    }

    [Fact]
    public async Task StaggerCleared_SkipsABoltThatDidNotChangeTheAllysStagger()
    {
        var analyzer = await Track(
            [AeonaTalents.ParadoxicalTwist],
            FleetingHourApply(800),
            EchoesOfRuinHeal(900, TankId, rawStagger: 500_000),
            BeginChannel(1_000),
            BarrageHeal(1_200, TankId, 400, rawStagger: 400_000),
            BarrageHeal(1_500, TankId, 400, rawStagger: 400_000),
            FleetingHourRemove(5_000));

        analyzer.Channels.ShouldHaveSingleItem().StaggerCleared.ShouldBe(150);
    }

    [Fact]
    public async Task StaggerCleared_CountsABoltLongAfterTheAllysLastStaggerChange()
    {
        var analyzer = await Track(
            [AeonaTalents.ParadoxicalTwist],
            FleetingHourApply(800),
            EchoesOfRuinHeal(900, TankId, rawStagger: 500_000),
            BeginChannel(1_000),
            BarrageHeal(3_000, TankId, 400, rawStagger: 400_000),
            FleetingHourRemove(5_000));

        analyzer.Channels.ShouldHaveSingleItem().StaggerCleared.ShouldBe(150);
    }

    [Fact]
    public async Task StaggerCleared_IsAbsentWithNoStaggerAmountBeforeAnyBolt()
    {
        var analyzer = await Track(
            [AeonaTalents.ParadoxicalTwist],
            FleetingHourApply(800),
            BeginChannel(1_000),
            BarrageHeal(1_200, TankId, 400, rawStagger: 400_000),
            FleetingHourRemove(5_000));

        analyzer.Channels.ShouldHaveSingleItem().StaggerCleared.ShouldBeNull();
    }

    [Fact]
    public async Task StaggerCleared_IsAbsentOnAnEnemyChannel()
    {
        var analyzer = await Track(
            EchoesOfRuinHeal(900, TankId, rawStagger: 500_000),
            BeginChannel(1_000),
            BarrageDamage(1_200, 500),
            BarrageHeal(1_200, TankId, 400, rawStagger: 300_000));

        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.Target.ShouldBe(BarrageTarget.Enemy);
        channel.StaggerCleared.ShouldBeNull();
    }

    [Fact]
    public async Task TemporalShift_NotTaken_LeavesTheFleetingHourBenefitAtZero()
    {
        var analyzer = await Track(
            FleetingHourApply(900),
            BeginChannel(1_000),
            BarrageDamage(1_200, 500),
            BarrageDamage(1_500, 600));

        analyzer.TemporalShiftTaken.ShouldBeFalse();
        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.BoltsWhileFleetingHourActive.ShouldBe(0);
        channel.FleetingHourDurationExtendedMs.ShouldBe(0);
        channel.FleetingHourCooldownReducedMs.ShouldBe(0);
        channel.FleetingHourActiveAtStart.ShouldBeTrue();
        analyzer.ChannelsUnderFleetingHour.ShouldBe(1);
    }

    [Fact]
    public async Task TemporalShift_AddsDurationForTheBoltsInsideTheWindow()
    {
        var analyzer = await Track(
            [AeonaTalents.TemporalShift],
            FleetingHourApply(900),
            BeginChannel(1_000),
            BarrageDamage(1_200, 500),
            BarrageDamage(1_500, 600),
            FleetingHourRemove(5_000));

        analyzer.TemporalShiftTaken.ShouldBeTrue();
        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.BoltsWhileFleetingHourActive.ShouldBe(2);
        channel.BoltsWhileFleetingHourInactive.ShouldBe(0);
        channel.FleetingHourDurationExtendedMs.ShouldBe(600);
        channel.FleetingHourCooldownReducedMs.ShouldBe(0);
        analyzer.FleetingHourDurationExtendedMs.ShouldBe(600);
    }

    [Fact]
    public async Task TemporalShift_ShortensTheFleetingHourCooldownForTheBoltsOutsideTheWindow()
    {
        var analyzer = await Track(
            [AeonaTalents.TemporalShift],
            FleetingHourCast(500),
            FleetingHourApply(500),
            FleetingHourRemove(900),
            BeginChannel(1_000),
            BarrageDamage(1_200, 500),
            BarrageDamage(1_500, 600));

        var channel = analyzer.Channels.ShouldHaveSingleItem();
        channel.BoltsWhileFleetingHourActive.ShouldBe(0);
        channel.BoltsWhileFleetingHourInactive.ShouldBe(2);
        channel.FleetingHourDurationExtendedMs.ShouldBe(0);
        channel.FleetingHourCooldownReducedMs.ShouldBe(600);
        analyzer.FleetingHourCooldownReducedMs.ShouldBe(600);
    }

    [Fact]
    public async Task TemporalShift_ReducesNothingWhenFleetingHourIsAlreadyAvailable()
    {
        var analyzer = await Track(
            [AeonaTalents.TemporalShift],
            BeginChannel(1_000),
            BarrageDamage(1_200, 500));

        analyzer.Channels.ShouldHaveSingleItem().FleetingHourCooldownReducedMs.ShouldBe(0);
        analyzer.FleetingHourCooldownReducedMs.ShouldBe(0);
    }

    [Fact]
    public async Task ParadoxicalTwist_IsReportedFromTheBuild()
    {
        var withTalent = await Track([AeonaTalents.ParadoxicalTwist], BeginChannel(1_000), BarrageDamage(1_200, 500));
        var withoutTalent = await Track(BeginChannel(1_000), BarrageDamage(1_200, 500));

        withTalent.ParadoxicalTwistTaken.ShouldBeTrue();
        withoutTalent.ParadoxicalTwistTaken.ShouldBeFalse();
    }

    [Fact]
    public async Task Channels_AreReachableThroughTheParser()
    {
        var parser = await AnalyzeAsync([Talented([]), BeginChannel(1_000), BarrageDamage(1_200, 500)]);

        var analyzer = parser.TemporalBarrage.ShouldNotBeNull();
        analyzer.Channels.ShouldHaveSingleItem().Damage.ShouldBe(500);
        analyzer.Statistic.ShouldNotBeNull();
    }

    private static BeginChannelEvent BeginChannel(int timestamp) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = -1,
        Ability = new Ability { Id = Spells.TemporalBarrage.FSLID },
    };

    private static EndChannelEvent EndChannel(int timestamp) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        Start = 1_000,
        Duration = timestamp - 1_000,
        Ability = new Ability { Id = Spells.TemporalBarrage.FSLID },
    };

    private static DamageEvent BarrageDamage(int timestamp, long amount) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = EnemyId,
        TargetInstance = 1,
        Amount = amount,
        Tick = true,
        Ability = new Ability { Id = Spells.TemporalBarrage.FSLID },
    };

    private static HealEvent BarrageHeal(int timestamp, int targetId, long amount, long overheal = 0, int? rawStagger = null) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = targetId,
        Amount = amount,
        Overheal = overheal,
        Ability = new Ability { Id = Spells.TemporalBarrage.FSLID },
        TargetResources = rawStagger is { } stagger ? StaggerResources(stagger) : null,
    };

    private static HealEvent EchoesOfRuinHeal(int timestamp, int targetId, int rawStagger) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = targetId,
        Amount = 100,
        Ability = new Ability { Id = Spells.EchoesOfRuin.FSLID },
        TargetResources = StaggerResources(rawStagger),
    };

    private static ActorResources StaggerResources(int rawStagger) => new()
    {
        HitPoints = TankMaxHitPoints / 2,
        MaxHitPoints = TankMaxHitPoints,
        Resources = [new ClassResource { Type = ResourceTypes.Stagger, Amount = rawStagger, Max = -100 }],
    };

    private static ApplyBuffEvent FleetingHourApply(int timestamp) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = PlayerId,
        Ability = new Ability { Id = Spells.FleetingHourSelfBuff.FSLID },
    };

    private static RemoveBuffEvent FleetingHourRemove(int timestamp) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = PlayerId,
        Ability = new Ability { Id = Spells.FleetingHourSelfBuff.FSLID },
    };

    private static CastEvent FleetingHourCast(int timestamp) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = -1,
        Ability = new Ability { Id = Spells.FleetingHour.FSLID },
    };

    private static CombatantInfoEvent Talented(int[] talents) => new()
    {
        SourceId = PlayerId,
        Talents = [.. talents.Select(id => new TalentInfo { Id = id })],
    };

    private static Task<TemporalBarrageAnalyzer> Track(params Event[] events) => Track([], events);

    private static async Task<TemporalBarrageAnalyzer> Track(int[] talents, params Event[] events)
    {
        var parser = await AnalyzeAsync([Talented(talents), .. events]);
        return parser.TemporalBarrage.ShouldNotBeNull();
    }

    private static async Task<AeonaCombatLogParser> AnalyzeAsync(params Event[] events)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreAnalysisServices();
        services.AddCoreAnalysis();
        services.AddAeonaAnalysis();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var parser = scope.ServiceProvider.GetRequiredService<AeonaCombatLogParser>();
        await parser.Analyze([.. events], PlayerId, new ReportDungeon(0, "Boss", 1, true, 0, DungeonEndTime, null, null, null));
        return parser;
    }
}
