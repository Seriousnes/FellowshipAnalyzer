using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common.Spells;
using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Heroes.Sylvie.Modules;

using Shouldly;

using Xunit;

using CoreItems = FellowshipAnalyzer.Core.Common.Items.Items;
using Spells = FellowshipAnalyzer.Core.Common.Spells.Sylvie.Spells;
using SylvieAbilities = FellowshipAnalyzer.Heroes.Sylvie.Modules.Abilities;

using static FellowshipAnalyzer.Heroes.Sylvie.Tests.Analysis.SylvieAnalysisFixture;

namespace FellowshipAnalyzer.Heroes.Sylvie.Tests.Analysis;

public sealed class SylvieSpellbookTests
{
    [Fact]
    public void EveryEntry_HasARealCategory()
    {
        var spellbook = new SylvieAbilities().Spellbook().ToList();

        Assert.NotEmpty(spellbook);
        Assert.DoesNotContain(spellbook, e => e.Category == SpellCategory.Uncategorized);
    }

    [Fact]
    public void NoEntry_DeclaresAGlobalCooldown()
    {
        foreach (var entry in new SylvieAbilities().Spellbook())
            entry.Gcd.ShouldBeNull();
    }

    [Fact]
    public void EnfeeblingRootsapIsOffTheGlobalCooldownAndCureAilmentIsOn()
    {
        var spellbook = new SylvieAbilities().Spellbook().ToList();

        Entry(spellbook, Spells.EnfeeblingRootsap).OnGlobalCooldown.ShouldBeFalse();
        Entry(spellbook, Spells.CureAilment).OnGlobalCooldown.ShouldBeTrue();
    }

    [Fact]
    public void CureAilmentStartsItsCooldownOnADispel()
    {
        var spellbook = new SylvieAbilities().Spellbook().ToList();

        Entry(spellbook, Spells.CureAilment).CooldownStartsOnDispel.ShouldBeTrue();
    }

    [Fact]
    public void EveryGlobalCooldownSpellHasFifteenHundredMillisecondsScaledByHaste()
    {
        var spells = new[]
        {
            CoreItems.RepositoryOfFrozenLight,
            Spells.FluttercallProtect,
            Spells.FluttercallEmbrace,
            Spells.CureAilment,
            Spells.FluttercallJubilee,
        };

        foreach (var spell in spells)
        {
            spell.GlobalCooldown.ShouldBe(1.5);
            spell.GlobalCooldownScalesWithHaste.ShouldBe(true);
        }

        Spells.EnfeeblingRootsap.GlobalCooldown.ShouldBeNull();
    }

    [Fact]
    public async Task ACureAilmentCastAtHasteZeroHasAFifteenHundredMillisecondGlobalCooldown()
    {
        var parser = await Analyze(Cast(PullStart + 1_000, Spells.CureAilment));

        var gcd = parser.Events.OfType<GlobalCooldownEvent>().ShouldHaveSingleItem();

        gcd.Duration.ShouldBe(1_500);
    }

    [Fact]
    public void BothHalvesOfBlueyAreInTheSpellbook()
    {
        var spellbook = new SylvieAbilities().Spellbook().ToList();

        spellbook.ShouldContain(entry => entry.PrimarySpell.FSLID == Spells.FluttercallProtect.FSLID);
        spellbook.ShouldContain(entry => entry.PrimarySpell.FSLID == Spells.FluttercallEmbrace.FSLID);
    }

    [Fact]
    public void EveryDefensiveEntryIsMarkedDefensive()
    {
        var spellbook = new SylvieAbilities().Spellbook().ToList();

        foreach (var entry in spellbook.Where(entry => entry.Category == SpellCategory.Defensive))
            entry.IsDefensive.ShouldBeTrue($"{entry.PrimarySpell.Name} is filed as Defensive but not marked IsDefensive");
    }

    [Fact]
    public void VineDamageIsAttributedToPricklyVine()
    {
        var vine = new SylvieAbilities().Spellbook()
            .Single(entry => entry.PrimarySpell.FSLID == Spells.PricklyVine.FSLID);

        vine.AdditionalSpells.ShouldNotBeNull()
            .ShouldContain(spell => spell.FSLID == Spells.PricklyVineDamage.FSLID);
    }

    [Fact]
    public void ManaCostsCoverEveryCostedAbilityInTheSpellbook()
    {
        var costed = new[]
        {
            Spells.Nettlebolt.FSLID,
            Spells.PricklyVine.FSLID,
            Spells.LifePetal.FSLID,
            Spells.HeartBloom.FSLID,
            Spells.IronleafWard.FSLID,
            Spells.CureAilment.FSLID,
            Spells.EnfeeblingRootsap.FSLID,
            Spells.SafeHaven.FSLID,
            Spells.HiddenTrail.FSLID,
            Spells.FluttercallHeal.FSLID,
            Spells.FluttercallRestoreLife.FSLID,
            Spells.FluttercallProtect.FSLID,
        };

        foreach (var id in costed)
            SylvieKit.ManaCost(id).ShouldBeGreaterThan(0);
    }

    [Fact]
    public void FluttercallProtectCostsManaAndFluttercallEmbraceIsFree()
    {
        SylvieKit.ManaCost(Spells.FluttercallProtect.FSLID).ShouldBe(18);
        SylvieKit.ManaCost(Spells.FluttercallEmbrace.FSLID).ShouldBe(0);
    }

    private static SpellbookAbility Entry(List<SpellbookAbility> spellbook, Spell spell) =>
        spellbook.Single(entry => entry.PrimarySpell.FSLID == spell.FSLID);

    [Fact]
    public void KitConstantsMatchTheSeasonThreeGameData()
    {
        SylvieKit.HeartBloomStoredShare(flowerPower: false).ShouldBe(0.12, 0.0001);
        SylvieKit.HeartBloomStoredShare(flowerPower: true).ShouldBe(0.08, 0.0001);
        SylvieKit.HeartBloomTickIntervalMs.ShouldBe(2_000);
        SylvieKit.HeartBloomDurationMs.ShouldBe(16_000);
        SylvieKit.NettleboltCooldownReductionMs.ShouldBe(1_500);
        SylvieKit.NettleboltCritCooldownReductionMs.ShouldBe(3_000);
        SylvieKit.BlueyAllyHealScaler.ShouldBe(2.0, 0.0001);
        SylvieKit.BlueySelfHealScaler.ShouldBe(1.5, 0.0001);
        SylvieKit.EmbraceManaCostScaler.ShouldBe(0.8, 0.0001);
        SylvieKit.FlutterflyHealPerVine.ShouldBe(0.03, 0.0001);
        SylvieKit.SafeHavenHealingTakenMultiplier.ShouldBe(1.4, 0.0001);
        SylvieKit.PricklyVineLifetimeMs.ShouldBe(27_000);
        SylvieKit.PricklyVineSpawnDurationMs.ShouldBe(1_000);
        SylvieKit.EnfeeblingRootsapTurretChannelDurationMs.ShouldBe(10_000);
        SylvieKit.LifePetalCharges.ShouldBe(2);
        SylvieKit.PinkFlutterflies.ShouldBe(4);
    }
}
