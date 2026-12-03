using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common.Spells.Xavian;
using FellowshipAnalyzer.Core.Events;

using XavianTalents = FellowshipAnalyzer.Core.Common.Spells.XavianTalents;

namespace FellowshipAnalyzer.Heroes.Xavian.Modules;

/// <summary>
/// Golden Hour: each proc applies the Golden Hour effect to the player and resets Omnistrike's cooldown. Every
/// application or refresh of the effect on the player is one proc, and each proc ends the Omnistrike cooldown in
/// <see cref="SpellUsable"/>.
/// </summary>
[RequiresTalent(XavianTalents.GoldenHour)]
[Dependency<SpellUsable>]
public sealed partial class GoldenHourAnalyzer : Analyzer
{
    /// <summary>Golden Hour procs across the dungeon.</summary>
    public int Procs { get; private set; }

    /// <summary>Procs arriving while Omnistrike was on cooldown. Each one reset that cooldown.</summary>
    public int Resets { get; private set; }

    [On<ApplyBuffEvent>(To = Actor.Player, Spell = nameof(Spells.GoldenHour))]
    private void OnApplied(ApplyBuffEvent e) => Proc(e.Timestamp);

    [On<RefreshBuffEvent>(To = Actor.Player, Spell = nameof(Spells.GoldenHour))]
    private void OnRefreshed(RefreshBuffEvent e) => Proc(e.Timestamp);

    private void Proc(int timestamp)
    {
        Procs++;
        if (!SpellUsable.IsOnCooldown(Spells.Omnistrike.FSLID)) return;

        Resets++;
        SpellUsable.EndCooldown(Spells.Omnistrike.FSLID, timestamp, restoreAllCharges: true);
    }
}
