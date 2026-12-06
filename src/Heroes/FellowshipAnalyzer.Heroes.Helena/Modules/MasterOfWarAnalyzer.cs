using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common;
using FellowshipAnalyzer.Core.Common.Spells.Helena;
using FellowshipAnalyzer.Core.Events;

using HelenaTalents = FellowshipAnalyzer.Core.Common.Spells.HelenaTalents;

namespace FellowshipAnalyzer.Heroes.Helena.Modules;

/// <summary>
/// Master of War: every attack Helena Blocks reduces Grand Melee's cooldown by
/// <see cref="GrandMeleeReductionMs"/> milliseconds. The reduction is applied to <see cref="SpellUsable"/> at each
/// blocked hit.
/// </summary>
[RequiresTalent(HelenaTalents.MasterOfWar)]
[Dependency<SpellUsable>]
public sealed partial class MasterOfWarAnalyzer : Analyzer
{
    /// <summary>The Grand Melee cooldown one Block removes.</summary>
    public static readonly int GrandMeleeReductionMs =
        (int)(TalentTuning.MasterOfWar.CooldownReductionInSeconds * 1000);

    /// <summary>Attacks Helena Blocked across the dungeon.</summary>
    public int Blocks { get; private set; }

    /// <summary>Milliseconds of Grand Melee cooldown progress Blocks generated, and how much of it shortened a running cooldown.</summary>
    public CooldownReductionResult CooldownReduction { get; private set; }

    [On<DamageEvent>(To = Actor.Player)]
    private void OnDamageTaken(DamageEvent damageEvent)
    {
        if (damageEvent.HitType != HitType.Block) return;

        Blocks++;
        CooldownReduction += SpellUsable.ReduceCooldown(
            Spells.GrandMelee.FSLID, GrandMeleeReductionMs, damageEvent.Timestamp);
    }
}
