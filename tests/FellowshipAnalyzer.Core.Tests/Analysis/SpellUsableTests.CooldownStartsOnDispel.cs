using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common;
using FellowshipAnalyzer.Core.Events;

using Xunit;

namespace FellowshipAnalyzer.Core.Tests.Analysis;

/// <summary>
/// Tests for <see cref="SpellbookAbility.CooldownStartsOnDispel"/>: the cooldown of a dispel ability starts
/// only for a cast followed by a <see cref="DispelEvent"/> from the player within
/// <see cref="SpellUsable.DispelWindowMs"/>, and its recharge runs from the cast.
/// </summary>
public sealed partial class SpellUsableTests
{
    private const int DispelSpellId = 501;
    private const int CdSecondsDispel = 6;
    private const int DispelRechargeMs = CdSecondsDispel * 1000;

    [Fact]
    public async Task DispelInsideTheWindow_StartsTheCooldownFromTheCast()
    {
        var (_, spellUsable, probe) = await Run(
        [
            CreateCast(1000, DispelSpellId),
            CreateDispel(1030, DispelSpellId),
            CreateFiller(20_000),
        ]);

        var begin = Assert.Single(probe.Updates, e =>
            e.Ability.FSLID == DispelSpellId && e.UpdateType == UpdateSpellUsableType.BeginCooldown);
        var end = Assert.Single(probe.Updates, e =>
            e.Ability.FSLID == DispelSpellId && e.UpdateType == UpdateSpellUsableType.EndCooldown);

        Assert.Equal(1030, begin.Timestamp);
        Assert.Equal(1000, begin.ChargeStartTimestamp);
        Assert.Equal(1000 + DispelRechargeMs, begin.ExpectedRechargeTimestamp);
        Assert.Equal(1000 + DispelRechargeMs, end.Timestamp);
        Assert.Empty(spellUsable.Drifts);
    }

    [Fact]
    public async Task DispelAtTheWindowEdge_StartsTheCooldown()
    {
        var (_, spellUsable, _) = await Run(
        [
            CreateCast(1000, DispelSpellId),
            CreateDispel(1000 + SpellUsable.DispelWindowMs, DispelSpellId),
        ]);

        Assert.False(spellUsable.IsAvailable(DispelSpellId));
        Assert.Equal(DispelRechargeMs - SpellUsable.DispelWindowMs, spellUsable.CooldownRemaining(DispelSpellId, 1000 + SpellUsable.DispelWindowMs));
    }

    [Fact]
    public async Task CastWithNoDispel_LeavesTheAbilityAvailable()
    {
        var (_, spellUsable, probe) = await Run(
        [
            CreateCast(1000, DispelSpellId),
            CreateCast(2000, DispelSpellId),
        ]);

        Assert.DoesNotContain(probe.Updates, e => e.Ability.FSLID == DispelSpellId);
        Assert.True(spellUsable.IsAvailable(DispelSpellId));
        Assert.Equal(1, spellUsable.ChargesAvailable(DispelSpellId));
        Assert.Equal(0, spellUsable.CooldownRemaining(DispelSpellId));
        Assert.Empty(spellUsable.Drifts);
        Assert.Equal(2, spellUsable.Casts.Count(cast => cast.Id == DispelSpellId));
    }

    [Fact]
    public async Task DispelLaterThanTheWindow_StartsNoCooldown()
    {
        var (_, spellUsable, probe) = await Run(
        [
            CreateCast(1000, DispelSpellId),
            CreateDispel(1000 + SpellUsable.DispelWindowMs + 1, DispelSpellId),
        ]);

        Assert.DoesNotContain(probe.Updates, e => e.Ability.FSLID == DispelSpellId);
        Assert.True(spellUsable.IsAvailable(DispelSpellId));
    }

    [Fact]
    public async Task TwoDispelsFromOneCast_StartOneCooldown()
    {
        var (_, spellUsable, probe) = await Run(
        [
            CreateCast(1000, DispelSpellId),
            CreateDispel(1010, DispelSpellId),
            CreateDispel(1020, DispelSpellId),
        ]);

        var updates = probe.Updates.Where(e => e.Ability.FSLID == DispelSpellId).ToList();

        Assert.Equal(UpdateSpellUsableType.BeginCooldown, Assert.Single(updates).UpdateType);
        Assert.Equal(0, spellUsable.ChargesAvailable(DispelSpellId));
        Assert.Empty(spellUsable.Drifts);
    }

    [Fact]
    public async Task DispelByAnotherSpell_StartsNoCooldownForTheDispelAbility()
    {
        var (_, spellUsable, probe) = await Run(
        [
            CreateCast(1000, DispelSpellId),
            CreateDispel(1010, SpellA),
        ]);

        Assert.DoesNotContain(probe.Updates, e => e.Ability.FSLID == DispelSpellId);
        Assert.DoesNotContain(probe.Updates, e => e.Ability.FSLID == SpellA);
        Assert.True(spellUsable.IsAvailable(DispelSpellId));
    }

    [Fact]
    public async Task OrdinaryAbility_StartsItsCooldownOnTheCast()
    {
        var (_, spellUsable, probe) = await Run([CreateCast(1000, SpellA)]);

        var begin = LastUpdate(probe, SpellA, UpdateSpellUsableType.BeginCooldown);

        Assert.Equal(1000, begin.Timestamp);
        Assert.Equal(1000 + CdSecondsA * 1000, begin.ExpectedRechargeTimestamp);
        Assert.False(spellUsable.IsAvailable(SpellA));
    }

    private static DispelEvent CreateDispel(int timestamp, int spellId) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = 12,
        Ability = new Ability { FSLID = spellId, Name = $"Spell {spellId}" },
        AbilityGameId = spellId,
        ExtraAbility = new Ability { FSLID = 1_009_999, Name = "Curse" },
        ExtraAbilityGameId = 1_009_999,
    };
}
