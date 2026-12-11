using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common;
using FellowshipAnalyzer.Core.Common.Spells;
using FellowshipAnalyzer.Core.Events;

using Xunit;

namespace FellowshipAnalyzer.Core.Tests.Analysis;

/// <summary>
/// Tests for the cooldown reset of a Warpstone: <see cref="Spells.WarpSickness"/> on the player restores
/// every charge of every ability.
/// </summary>
public sealed partial class SpellUsableTests
{
    [Fact]
    public async Task Warp_RestoresEveryChargeOfEveryAbility()
    {
        var (_, spellUsable, probe) = await Run(
        [
            CreateCast(1000, SpellA),
            CreateCast(1500, SpellB),
            CreateCast(2000, SpellB),
            CreateCast(2500, SpellE),
            CreateCast(3000, SpellE),
            CreateWarp(4000, PlayerId),
        ]);

        Assert.Empty(spellUsable.GetSpellsOnCooldown());
        Assert.Equal(1, spellUsable.ChargesAvailable(SpellA));
        Assert.Equal(2, spellUsable.ChargesAvailable(SpellB));
        Assert.Equal(2, spellUsable.ChargesAvailable(SpellE));
        Assert.Equal(4000, LastUpdate(probe, SpellA, UpdateSpellUsableType.EndCooldown).Timestamp);
        Assert.Equal(4000, LastUpdate(probe, SpellB, UpdateSpellUsableType.EndCooldown).Timestamp);
        Assert.Equal(4000, LastUpdate(probe, SpellE, UpdateSpellUsableType.EndCooldown).Timestamp);
    }

    [Fact]
    public async Task CastAfterAWarp_StartsAFullCooldownWithNoDrift()
    {
        var (_, spellUsable, probe) = await Run(
        [
            CreateCast(1000, SpellA),
            CreateWarp(4000, PlayerId),
            CreateCast(5000, SpellA),
        ]);

        Assert.Empty(spellUsable.Drifts);
        Assert.Equal(15_000, LastUpdate(probe, SpellA, UpdateSpellUsableType.BeginCooldown).ExpectedRechargeTimestamp);
    }

    [Fact]
    public async Task WarpByAnotherPlayer_LeavesTheCooldownRunning()
    {
        var (_, spellUsable, _) = await Run(
        [
            CreateCast(1000, SpellA),
            CreateWarp(4000, PlayerId + 1),
        ]);

        Assert.True(spellUsable.IsOnCooldown(SpellA));
    }

    private static ApplyDebuffEvent CreateWarp(int timestamp, int playerId) => new()
    {
        Timestamp = timestamp,
        SourceId = playerId,
        TargetId = playerId,
        Ability = new Ability { FSLID = Spells.WarpSickness.FSLID, Name = Spells.WarpSickness.Name },
    };
}
