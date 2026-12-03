using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common.Spells.Xavian;
using FellowshipAnalyzer.Core.Events;

using XavianTalents = FellowshipAnalyzer.Core.Common.Spells.XavianTalents;

namespace FellowshipAnalyzer.Heroes.Xavian.Modules;

/// <summary>One Rising Sun reset of the Solar Blades cooldown.</summary>
/// <param name="OmnistrikeTimestamp">The Omnistrike cast credited with the reset.</param>
/// <param name="SolarBladesTimestamp">The Solar Blades cast with cooldown left.</param>
/// <param name="CooldownRemainingMs">Milliseconds of Solar Blades cooldown left at that cast.</param>
public sealed record RisingSunReset(int OmnistrikeTimestamp, int SolarBladesTimestamp, int CooldownRemainingMs);

/// <summary>
/// Rising Sun: each Omnistrike cast with a target has a chance to reset the Solar Blades cooldown. The log has no
/// event for the proc, so a reset is counted when Solar Blades is cast with more than
/// <see cref="SpellUsable.CooldownLagMargin"/> milliseconds of cooldown left after an Omnistrike cast since the
/// previous Solar Blades cast. The reset ends the Solar Blades cooldown in <see cref="SpellUsable"/> before the
/// cast spends it. Procs arriving with Solar Blades available are not counted.
/// </summary>
[RequiresTalent(XavianTalents.RisingSun)]
[Dependency<SpellUsable>]
[Before<SpellUsable>]
public sealed partial class RisingSunAnalyzer : Analyzer
{
    private readonly List<RisingSunReset> _resets = [];

    private int? _omnistrikeAt;

    /// <summary>Omnistrike casts across the dungeon.</summary>
    public int OmnistrikeCasts { get; private set; }

    /// <summary>Every Solar Blades reset, in the order the Solar Blades casts occurred.</summary>
    public IReadOnlyList<RisingSunReset> Resets => _resets;

    [On<CastEvent>(By = Actor.Player, Spell = nameof(Spells.Omnistrike))]
    private void OnOmnistrike(CastEvent e)
    {
        OmnistrikeCasts++;
        _omnistrikeAt = e.Timestamp;
    }

    [On<CastEvent>(By = Actor.Player, Spell = nameof(Spells.SolarBlades))]
    private void OnSolarBlades(CastEvent e)
    {
        var omnistrikeAt = _omnistrikeAt;
        _omnistrikeAt = null;
        if (omnistrikeAt is not { } at) return;

        var remaining = SpellUsable.CooldownRemaining(Spells.SolarBlades.FSLID, e.Timestamp);
        if (remaining <= SpellUsable.CooldownLagMargin) return;

        SpellUsable.EndCooldown(Spells.SolarBlades.FSLID, e.Timestamp, restoreAllCharges: true);
        _resets.Add(new RisingSunReset(at, e.Timestamp, remaining));
    }
}
