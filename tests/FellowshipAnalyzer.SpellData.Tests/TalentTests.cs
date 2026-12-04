using FellowshipAnalyzer.Core.Common.Spells;
using FellowshipAnalyzer.SpellData;
using FellowshipAnalyzer.SpellData.Model;
using FellowshipAnalyzer.SpellData.Sources;

using Shouldly;

using Xunit;

namespace FellowshipAnalyzer.SpellData.Tests;

public class TalentTests
{
    [Theory]
    [InlineData("Assassin's Guile", "AssassinsGuile")]
    [InlineData("Sword & Board", "SwordAndBoard")]
    [InlineData("Striker's Aim", "StrikersAim")]
    [InlineData("Maiden's Doom", "MaidensDoom")]
    [InlineData("Blood & Thunder", "BloodAndThunder")]
    public void TalentMember_KeepsTheLettersAfterAnApostropheAndReadsAmpersandAsAnd(string name, string expected) =>
        MemberNaming.TalentMember(name).ShouldBe(expected);

    [Fact]
    public void Run_SlotsEveryTalentTheExportDeclaresToItsHero()
    {
        var result = MergeEngine.Run(MergeInputs.Load());

        result.Talents.Count.ShouldBe(216);
        result.Talents.Select(t => t.Scope).Distinct().Count().ShouldBe(12);
        result.Talents.GroupBy(t => t.Scope).ShouldAllBe(hero => hero.Count() == 18);
    }

    [Fact]
    public void Run_TakesMacabreStratagemsIdFromTheExportAndItsLoggedIdFromTheOverride()
    {
        var result = MergeEngine.Run(MergeInputs.Load());

        var talent = result.Talents.Single(t => t.Scope == "mara" && t.Member == "MacabreStratagem").Spell
            .ShouldBeOfType<Talent>();
        talent.Id.ShouldBe(8);
        talent.UniqueTalentId.ShouldBe(10000);
        talent.FSLID.Value.ShouldBe(2010000);
    }

    [Fact]
    public void Run_GivesNoOtherTalentAUniqueTalentId()
    {
        var result = MergeEngine.Run(MergeInputs.Load());

        result.Talents
            .Where(t => !(t.Scope == "mara" && t.Member == "MacabreStratagem"))
            .ShouldAllBe(t => ((Talent)t.Spell).UniqueTalentId == null);
    }

    [Fact]
    public void Run_ReportsATalentsOverrideForAMemberTheExportSlotsNoTalentFor()
    {
        var inputs = MergeInputs.Load() with
        {
            Overrides = OverridesSource.FromInline("""{ "talents": { "mara": { "NoSuchTalent": { "uniqueTalentId": 1 } } } }"""),
        };

        var result = MergeEngine.Run(inputs);

        result.Gaps.ShouldContain(new Gap("mara", "NoSuchTalent", GapKind.UnslottedTalentOverride));
    }

    [Fact]
    public void Run_ReadsTheTalentsSectionAsNoSpellScope()
    {
        var inputs = MergeInputs.Load() with
        {
            Overrides = OverridesSource.FromInline("""{ "talents": { "mara": { "MacabreStratagem": { "uniqueTalentId": 10000 } } } }"""),
        };

        var result = MergeEngine.Run(inputs);

        inputs.Overrides.ByScopeAndMember.ShouldNotContainKey("talents");
        result.Gaps.ShouldNotContain(g => g.Scope == "talents");
        result.Spells.ShouldNotContain(s => s.Scope == "talents");
        result.Gaps.ShouldNotContain(g => g.Kind == GapKind.UnslottedTalentOverride);
    }

    [Fact]
    public void Deserialize_RoundTripsUniqueTalentId()
    {
        var original = MergeEngine.Run(MergeInputs.Load());
        var restored = SpellDbWriter.Deserialize(SpellDbWriter.Serialize(original));

        restored.Talents.Single(t => t.Scope == "mara" && t.Member == "MacabreStratagem").Spell
            .ShouldBeOfType<Talent>().UniqueTalentId.ShouldBe(10000);
    }

    [Fact]
    public void Run_NamesEveryTalentAsAValidIdentifierWithoutCollidingInsideAHero()
    {
        var result = MergeEngine.Run(MergeInputs.Load());

        result.Talents.ShouldAllBe(t => MemberNaming.IsValidIdentifier(t.Member));
        result.Talents.GroupBy(t => (t.Scope, t.Member)).ShouldAllBe(g => g.Count() == 1);
    }

    [Fact]
    public void Run_GivesEveryTalentAnIcon() =>
        MergeEngine.Run(MergeInputs.Load()).Talents.ShouldAllBe(t => t.Spell.Icon.Length > 0);

    [Fact]
    public void Deserialize_RoundTripsTheTalentsSection()
    {
        var original = MergeEngine.Run(MergeInputs.Load());
        var restored = SpellDbWriter.Deserialize(SpellDbWriter.Serialize(original));

        restored.Talents.Count.ShouldBe(original.Talents.Count);
        restored.Talents.Select(t => (t.Scope, t.Member, t.Spell.Id))
            .ShouldBe(original.Talents.Select(t => (t.Scope, t.Member, t.Spell.Id)), ignoreOrder: true);
    }
}
