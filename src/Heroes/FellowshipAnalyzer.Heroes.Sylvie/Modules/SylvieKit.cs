using FellowshipAnalyzer.Core.Common.Spells.Sylvie;
using FellowshipAnalyzer.Core.Game;

using SpellRegistry = FellowshipAnalyzer.Core.Common.Spells.SpellRegistry;

namespace FellowshipAnalyzer.Heroes.Sylvie.Modules;

public static class SylvieKit
{
    public static readonly double EmbraceManaCostScaler = SpellTuning.FluttercallEmbraceBuff.ManaCostScaler;

    /// <summary>A Prickly Vine's <c>Lifetime</c>, the duration of its damage effect.</summary>
    public const int PricklyVineLifetimeMs = 27_000;

    /// <summary>A Prickly Vine's <c>SpawnDuration</c>.</summary>
    public static readonly int PricklyVineSpawnDurationMs = (int)(SpellTuning.PricklyVineDamage.SpawnDuration * 1000);

    /// <summary>The mean of a Prickly Vine's <c>RandomSpawnDelay</c>, uniform from 0 to 400 ms.</summary>
    public const int PricklyVineRandomSpawnDelayMs = 200;

    /// <summary>A Prickly Vine's <c>AnimationProjectileFireDelay</c>.</summary>
    public const int PricklyVineAnimationProjectileFireDelayMs = 305;

    /// <summary>The second a Prickly Vine's <c>DespawnTimer</c> adds past its other delays.</summary>
    public const int PricklyVineDespawnTimerExtraMs = 1_000;

    /// <summary>The delay <c>StartDespawn</c> waits between a Prickly Vine withering and its destruction.</summary>
    public const int PricklyVineWitherToDestroyMs = 2_000;

    /// <summary>Time from a Prickly Vine's spawn to its wither.</summary>
    public static int PricklyVineSpawnToWitherMs =>
        PricklyVineLifetimeMs + PricklyVineSpawnDurationMs + PricklyVineRandomSpawnDelayMs
        + PricklyVineAnimationProjectileFireDelayMs + PricklyVineDespawnTimerExtraMs;

    /// <summary>Time from a Prickly Vine's spawn to its destruction.</summary>
    public static int PricklyVineSpawnToDestroyMs => PricklyVineSpawnToWitherMs + PricklyVineWitherToDestroyMs;

    /// <summary>Time from an Enfeebling Rootsap cast to the wither of the Prickly Vine it commands.</summary>
    public static readonly int EnfeeblingRootsapTurretChannelDurationMs = (int)(SpellTuning.EnfeeblingRootsap.TurretChannelDuration * 1000);

    /// <summary>Flutterfly Healing increase per live Prickly Vine.</summary>
    public const double FlutterflyHealPerVine = 0.03;

    public const double SafeHavenHealingTakenMultiplier = 1.4;

    public const int SafeHavenDurationMs = 15_000;

    public static readonly double BlueyAllyHealScaler = SpellTuning.FluttercallProtectBuff.HotHealScaler;

    public static readonly double BlueySelfHealScaler = SpellTuning.FluttercallEmbraceBuff.HotHealScaler;

    /// <summary>Share of Flutterfly Healing a Heart Bloom stores, with or without the Flower Power talent.</summary>
    public static double HeartBloomStoredShare(bool flowerPower) => flowerPower
        ? TalentTuning.FlowerPower.Charges_AccumulatedHealScaler
        : SpellTuning.HeartBloom.AccumulatedHealScalar;

    public static readonly int HeartBloomTickIntervalMs = (int)(SpellTuning.HeartBloom.TickInterval * 1000);

    public static readonly int HeartBloomDurationMs = (int)(SpellTuning.HeartBloom.Duration * 1000);

    /// <summary>Heart Bloom releases in one cast, one per tick interval over its duration.</summary>
    public static int HeartBloomReleases => HeartBloomDurationMs / HeartBloomTickIntervalMs;

    /// <summary>Least stored healing with which a Heart Bloom tick releases. The actor Blueprint skips a tick with less.</summary>
    public const double HeartBloomMinimumRelease = 1;

    /// <summary>Count of a Heart Bloom's first releases In Bloom increases.</summary>
    public static readonly int InBloomReleases = (int)Math.Round(TalentTuning.InBloom.IncreasedEarlyPulses_NumberOfPulses);

    /// <summary>Factor In Bloom gives each of those releases.</summary>
    public static readonly double InBloomHealScale = TalentTuning.InBloom.IncreasedEarlyPulses_HealScale;

    public static readonly int NettleboltCooldownReductionMs = (int)(SpellTuning.NettleboltCooldownReduction.CooldownReductionInSecondsDamage * 1000);

    public static readonly int NettleboltCritCooldownReductionMs = (int)(SpellTuning.NettleboltCooldownReduction.CooldownReductionInSecondsCrit * 1000);

    public static int LifePetalCharges => Spells.LifePetal.Charges;

    public const int PinkFlutterflies = 4;

    public const int RestoreLifeFlutterflies = 2;

    /// <summary>The listed mana cost of <paramref name="spellId"/> before the Fluttercall: Embrace discount; 0 for a spell that spends no mana.</summary>
    public static int ManaCost(int spellId) => SpellRegistry.MaybeGet(spellId)?.Cost(ResourceTypes.Mana) ?? 0;
}
