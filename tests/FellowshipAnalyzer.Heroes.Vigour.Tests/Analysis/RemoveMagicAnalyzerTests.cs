using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common;
using FellowshipAnalyzer.Core.Events;

using Shouldly;

using Xunit;

using Spells = FellowshipAnalyzer.Core.Common.Spells.Vigour.Spells;

using static FellowshipAnalyzer.Heroes.Vigour.Tests.Analysis.VigourAnalysisFixture;

namespace FellowshipAnalyzer.Heroes.Vigour.Tests.Analysis;

public sealed class RemoveMagicAnalyzerTests
{
    [Fact]
    public async Task CastsAreSplitByWhetherTheyDispelled()
    {
        var parser = await Analyze(
            Cast(PullStart, Spells.RemoveMagic, AllyId),
            Cast(PullStart + 7_000, Spells.RemoveMagic, AllyId),
            Dispel(PullStart + 7_000, Spells.RemoveMagic, AllyId),
            Cast(PullStart + 8_000, Spells.Dawnflare));

        var analyzer = parser.RemoveMagic.ShouldNotBeNull();

        analyzer.Casts.ShouldBe(2);
        analyzer.CastsWithDispel.ShouldBe(1);
        analyzer.CastsWithoutDispel.ShouldBe(1);
        analyzer.Dispels.ShouldBe(1);
    }

    [Fact]
    public async Task ACastWithNoDispelLeavesRemoveMagicAvailable()
    {
        var parser = await Analyze(Cast(PullEnd - 1_000, Spells.RemoveMagic, AllyId));

        var spellUsable = parser.GetModule<SpellUsable>().ShouldNotBeNull();

        spellUsable.IsAvailable(Spells.RemoveMagic.FSLID).ShouldBeTrue();
        parser.Events.OfType<UpdateSpellUsableEvent>()
            .ShouldNotContain(e => e.Ability.FSLID == Spells.RemoveMagic.FSLID);
    }

    [Fact]
    public async Task ACastWithADispelPutsRemoveMagicOnCooldownFromTheCast()
    {
        const int castAt = PullEnd - 1_000;

        var parser = await Analyze(
            Cast(castAt, Spells.RemoveMagic, AllyId),
            Dispel(castAt + 20, Spells.RemoveMagic, AllyId));

        var spellUsable = parser.GetModule<SpellUsable>().ShouldNotBeNull();

        spellUsable.IsAvailable(Spells.RemoveMagic.FSLID).ShouldBeFalse();
        parser.Events.OfType<UpdateSpellUsableEvent>()
            .Where(e => e.Ability.FSLID == Spells.RemoveMagic.FSLID && e.UpdateType == UpdateSpellUsableType.BeginCooldown)
            .ShouldHaveSingleItem()
            .ExpectedRechargeTimestamp.ShouldBe(castAt + (int)(Spells.RemoveMagic.Cooldown.ShouldNotBeNull() * 1000));
    }
}
