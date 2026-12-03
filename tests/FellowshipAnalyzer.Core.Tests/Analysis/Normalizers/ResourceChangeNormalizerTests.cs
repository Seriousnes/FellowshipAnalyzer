using FellowshipAnalyzer.Core.Analysis.Normalizers;
using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Core.Game;

using Xunit;

namespace FellowshipAnalyzer.Core.Tests.Analysis.Normalizers;

public sealed class ResourceChangeNormalizerTests
{
    private const int PlayerId = 1;
    private const int TankId = 2;
    private const int BossId = 50;
    private const int Strike = 2262;
    private const int Mend = 2294;
    private const int Cleave = 3001;

    [Fact]
    public void Normalize_AUnitsFirstReading_IsAChangeFromZeroWithNoPreviousAmount()
    {
        var damage = Damage(1_000, Strike, Block(ResourceTypes.Primary, 40, 100));

        var result = Run(damage);

        Assert.Same(damage, result[0]);
        var change = Assert.IsType<ResourceChangeEvent>(result[1]);
        Assert.Equal(40, change.ResourceChange);
        Assert.Equal(40, change.ResourceAmount);
        Assert.Equal(100, change.ResourceMax);
        Assert.Null(change.PreviousResourceAmount);
        Assert.Same(damage, change.Trigger);
        Assert.True(change.Fabricated);
    }

    [Fact]
    public void Normalize_AnUnchangedResource_RaisesNoFurtherChange()
    {
        var first = Damage(1_000, Strike, Block(ResourceTypes.Primary, 40, 100));
        var second = Damage(1_500, Strike, Block(ResourceTypes.Primary, 40, 100));

        var result = Run(first, second);

        Assert.Single(result.OfType<ResourceChangeEvent>());
    }

    [Fact]
    public void Normalize_AChangedResource_FollowsTheEventThatRevealedIt()
    {
        var first = Damage(1_000, Strike, Block(ResourceTypes.Primary, 40, 100));
        var second = Damage(1_500, Strike, Block(ResourceTypes.Primary, 25, 100));

        var result = Run(first, second);

        Assert.Same(second, result[2]);
        var change = Assert.IsType<ResourceChangeEvent>(result[3]);
        Assert.Equal(-15, change.ResourceChange);
        Assert.Equal(40, change.PreviousResourceAmount);
        Assert.Equal(25, change.ResourceAmount);
        Assert.Equal(1_500, change.Timestamp);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Normalize_AChangeAnEnemyCastRevealsAtAHitsTimestamp_FollowsTheHitAndTheCast(bool hitFirst)
    {
        var earlier = Damage(500, Strike, Block(ResourceTypes.Primary, 40, 100));
        var hit = new DamageEvent
        {
            Timestamp = 1_000,
            SourceId = BossId,
            TargetId = PlayerId,
            Ability = new Ability { Id = Cleave },
        };
        var cast = EnemyCast(1_000, Block(ResourceTypes.Primary, 25, 100));

        var result = hitFirst ? Run(earlier, hit, cast) : Run(earlier, cast, hit);

        var change = Assert.IsType<ResourceChangeEvent>(result[^1]);
        Assert.Same(cast, change.Trigger);
        Assert.Equal(40, change.PreviousResourceAmount);
        Assert.True(result.IndexOf(hit) < result.Count - 1);
        Assert.True(result.IndexOf(cast) < result.Count - 1);
    }

    [Fact]
    public void Normalize_AChange_FollowsALaterEventOfItsTimestampWithNoBlock()
    {
        var damage = Damage(1_000, Strike, Block(ResourceTypes.Primary, 40, 100));
        var buff = new ApplyBuffEvent
        {
            Timestamp = 1_000,
            SourceId = PlayerId,
            TargetId = PlayerId,
            Ability = new Ability { Id = Mend },
        };

        var result = Run(damage, buff);

        Assert.Same(damage, result[0]);
        Assert.Same(buff, result[1]);
        Assert.IsType<ResourceChangeEvent>(result[2]);
    }

    [Fact]
    public void Normalize_AChangeACastsOwnSourceBlockReveals_PrecedesTheCast()
    {
        var cast = PlayerCast(1_000, Block(ResourceTypes.Primary, 40, 100));

        var result = Run(cast);

        var change = Assert.IsType<ResourceChangeEvent>(result[0]);
        Assert.Same(cast, change.Trigger);
        Assert.Same(cast, result[1]);
    }

    [Fact]
    public void Normalize_AChangeReadFromADamageEvent_PrecedesTheSameUnitsCastLaterAtItsTimestamp()
    {
        var damage = Damage(1_000, Strike, Block(ResourceTypes.Primary, 40, 100));
        var cast = PlayerCast(1_000, null);

        var result = Run(damage, cast);

        Assert.Same(damage, result[0]);
        Assert.Same(damage, Assert.IsType<ResourceChangeEvent>(result[1]).Trigger);
        Assert.Same(cast, result[2]);
    }

    [Fact]
    public void Normalize_AnotherUnitsPendingChange_StaysAfterACast()
    {
        var heal = new HealEvent
        {
            Timestamp = 1_000,
            SourceId = PlayerId,
            TargetId = TankId,
            Ability = new Ability { Id = Mend },
            TargetResources = Block(ResourceTypes.Stagger, 5_000, -1),
        };
        var cast = PlayerCast(1_000, Block(ResourceTypes.Primary, 40, 100));

        var result = Run(heal, cast);

        Assert.Same(heal, result[0]);
        Assert.Equal(PlayerId, Assert.IsType<ResourceChangeEvent>(result[1]).SourceId);
        Assert.Same(cast, result[2]);
        Assert.Equal(TankId, Assert.IsType<ResourceChangeEvent>(result[3]).SourceId);
    }

    [Fact]
    public void Normalize_AChangeAnEnemyCastsTargetBlockReveals_FollowsTheCast()
    {
        var cast = EnemyCast(1_000, Block(ResourceTypes.Primary, 40, 100));

        var result = Run(cast);

        Assert.Same(cast, result[0]);
        var change = Assert.IsType<ResourceChangeEvent>(result[1]);
        Assert.Equal(PlayerId, change.SourceId);
    }

    [Fact]
    public void Normalize_AChange_DoesNotCrossAPullEndOrDungeonEndOfItsTimestamp()
    {
        var damage = Damage(1_000, Strike, Block(ResourceTypes.Primary, 40, 100));
        var pullEnd = new PullEndEvent { Timestamp = 1_000 };
        var dungeonEnd = new DungeonEndEvent { Timestamp = 1_000 };

        var result = Run(damage, pullEnd, dungeonEnd);

        Assert.Same(damage, result[0]);
        Assert.IsType<ResourceChangeEvent>(result[1]);
        Assert.Same(pullEnd, result[2]);
        Assert.Same(dungeonEnd, result[^1]);
    }

    [Fact]
    public void Normalize_AChange_DoesNotCrossAPullStartOfItsTimestamp()
    {
        var damage = Damage(1_000, Strike, Block(ResourceTypes.Primary, 40, 100));
        var pullStart = new PullStartEvent { Timestamp = 1_000, End = new PullEndEvent { Timestamp = 2_000 } };

        var result = Run(damage, pullStart);

        Assert.Same(damage, result[0]);
        Assert.IsType<ResourceChangeEvent>(result[1]);
        Assert.Same(pullStart, result[2]);
    }

    [Fact]
    public void Normalize_SeveralChangesAtOneTimestamp_KeepReadingOrder()
    {
        var first = Damage(1_000, Strike, Block(ResourceTypes.Primary, 40, 100));
        var heal = new HealEvent
        {
            Timestamp = 1_000,
            SourceId = PlayerId,
            TargetId = TankId,
            Ability = new Ability { Id = Mend },
            TargetResources = Block(ResourceTypes.Stagger, 5_000, -1),
        };
        var second = Damage(1_000, Strike, Block(ResourceTypes.Primary, 30, 100));

        var result = Run(first, heal, second);

        Event[] read = [first, heal, second];
        Assert.Equal(read, result.Take(3));
        Assert.Equal(read, result.Skip(3).Cast<ResourceChangeEvent>().Select(change => change.Trigger!));
    }

    [Fact]
    public void Normalize_EveryResourceInABlock_RaisesItsOwnChange()
    {
        var damage = Damage(
            1_000,
            Strike,
            new ActorResources
            {
                Resources =
                [
                    new ClassResource { Type = ResourceTypes.Mana, Amount = 500, Max = 1_000 },
                    new ClassResource { Type = ResourceTypes.Primary, Amount = 40, Max = 100 },
                ],
            });

        var result = Run(damage);

        Assert.Equal(
            [ResourceTypes.Mana, ResourceTypes.Primary],
            result.OfType<ResourceChangeEvent>().Select(change => change.ResourceChangeType));
    }

    [Fact]
    public void Normalize_AChangeOnTheTargetsBlock_NamesTheTargetAsTheUnitWhoseResourceChanged()
    {
        var resources = Block(ResourceTypes.Stagger, 5_000, -1);
        var heal = new HealEvent
        {
            Timestamp = 1_000,
            SourceId = PlayerId,
            TargetId = TankId,
            Ability = new Ability { Id = Mend },
            TargetResources = resources,
        };

        var change = Assert.Single(Run(heal).OfType<ResourceChangeEvent>());

        Assert.Equal(TankId, change.SourceId);
        Assert.Equal(TankId, change.TargetId);
        Assert.Equal(Mend, change.Ability.Id);
        Assert.Same(resources, change.UnitResources);
    }

    [Fact]
    public void Normalize_EachUnitsResources_AreComparedOnlyWithItsOwn()
    {
        var player = Damage(1_000, Strike, Block(ResourceTypes.Stagger, 300, -1));
        var tank = new HealEvent
        {
            Timestamp = 1_100,
            SourceId = PlayerId,
            TargetId = TankId,
            Ability = new Ability { Id = Mend },
            TargetResources = Block(ResourceTypes.Stagger, 300, -1),
        };

        var changes = Run(player, tank).OfType<ResourceChangeEvent>().ToList();

        Assert.Equal([PlayerId, TankId], changes.Select(change => change.SourceId));
        Assert.All(changes, change => Assert.Null(change.PreviousResourceAmount));
    }

    [Fact]
    public void Normalize_AChangeACastsBlockRevealed_NamesNoAbility()
    {
        var cast = PlayerCast(1_000, Block(ResourceTypes.Primary, 40, 100));

        var change = Assert.Single(Run(cast).OfType<ResourceChangeEvent>());

        Assert.Same(Ability.UnknownAbility, change.Ability);
    }

    [Fact]
    public void Normalize_AChangeInMaximumAlone_RaisesAChangeOfZero()
    {
        var first = Damage(1_000, Strike, Block(ResourceTypes.Primary, 40, 100));
        var second = Damage(1_500, Strike, Block(ResourceTypes.Primary, 40, 120));

        var change = Run(first, second).OfType<ResourceChangeEvent>().Last();

        Assert.Equal(0, change.ResourceChange);
        Assert.Equal(120, change.ResourceMax);
    }

    private static List<Event> Run(params Event[] events) =>
        new ResourceChangeNormalizer().Normalize([.. events], PlayerId);

    private static ActorResources Block(ResourceTypes type, int amount, int max) => new()
    {
        HitPoints = 10_000,
        MaxHitPoints = 20_000,
        Resources = [new ClassResource { Type = type, Amount = amount, Max = max }],
    };

    private static DamageEvent Damage(int timestamp, int abilityId, ActorResources sourceResources) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = BossId,
        Ability = new Ability { Id = abilityId },
        SourceResources = sourceResources,
    };

    private static CastEvent PlayerCast(int timestamp, ActorResources? sourceResources) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = BossId,
        Ability = new Ability { Id = Strike },
        SourceResources = sourceResources,
    };

    private static CastEvent EnemyCast(int timestamp, ActorResources targetResources) => new()
    {
        Timestamp = timestamp,
        SourceId = BossId,
        TargetId = PlayerId,
        Ability = new Ability { Id = Cleave },
        TargetResources = targetResources,
    };
}
