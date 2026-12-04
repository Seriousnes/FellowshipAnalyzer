using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common.Spells.Sylvie;
using FellowshipAnalyzer.Core.Events;

using CoreSpells = FellowshipAnalyzer.Core.Common.Spells.Spells;

namespace FellowshipAnalyzer.Heroes.Sylvie.Modules;

public sealed partial class PricklyVineTracker : Analyzer
{
    private readonly List<PricklyVine> _vines = [];

    /// <summary>Every Prickly Vine of the report, in spawn order.</summary>
    public IReadOnlyList<PricklyVine> Vines => _vines;

    public bool UnrelentingThicketEquipped => Owner.SelectedCombatant.HasLegendary(Legendaries.UnrelentingThicket.Id);

    /// <summary>Prickly Vines alive at <paramref name="timestamp"/>, from spawn up to destruction.</summary>
    public int LiveAt(int timestamp) => _vines.Count(vine => vine.IsAliveAt(timestamp));

    [On<CastEvent>(By = Actor.Player, Spell = nameof(Spells.PricklyVine))]
    private void OnPricklyVine(CastEvent castEvent) =>
        Spawn(castEvent.Timestamp, PricklyVineSource.Cast, (int)SpellTuning.PricklyVine.NumTurrets);

    [On<CastEvent>(By = Actor.Player, Spell = nameof(Spells.FluttercallJubilee))]
    private void OnFluttercallJubilee(CastEvent castEvent) =>
        Spawn(castEvent.Timestamp, PricklyVineSource.FluttercallJubilee, (int)SpellTuning.FluttercallJubilee.NumOfTurrets);

    [On<CastEvent>(By = Actor.Player, Spell = nameof(Spells.IronleafWard))]
    private void OnIronleafWard(CastEvent castEvent)
    {
        if (!UnrelentingThicketEquipped) return;

        Spawn(castEvent.Timestamp, PricklyVineSource.UnrelentingThicket, (int)LegendaryTuning.UnrelentingThicket.NumberTurretsSpawned);
    }

    [On<ApplyBuffEvent>(By = Actor.Player, To = Actor.Player, Spell = nameof(CoreSpells.RisingSpirit))]
    private void OnSpiritRefund(ApplyBuffEvent buffEvent) => Spawn(buffEvent.Timestamp, PricklyVineSource.SpiritRefund, 1);

    [On<ApplyBuffStackEvent>(By = Actor.Player, To = Actor.Player, Spell = nameof(CoreSpells.RisingSpirit))]
    private void OnSpiritRefundStack(ApplyBuffStackEvent buffEvent) => Spawn(buffEvent.Timestamp, PricklyVineSource.SpiritRefund, 1);

    [On<CastEvent>(By = Actor.Player, Spell = nameof(Spells.EnfeeblingRootsap))]
    private void OnEnfeeblingRootsap(CastEvent castEvent)
    {
        var commanded = _vines
            .Where(vine => !vine.Commanded && vine.Spawn <= castEvent.Timestamp && vine.Wither > castEvent.Timestamp)
            .MinBy(vine => vine.Wither);

        commanded?.Command(castEvent.Timestamp + SylvieKit.EnfeeblingRootsapTurretChannelDurationMs);
    }

    private void Spawn(int timestamp, PricklyVineSource source, int count)
    {
        for (var index = 0; index < count; index++)
            _vines.Add(new PricklyVine(timestamp, source));
    }
}

/// <summary>What spawned a Prickly Vine.</summary>
public enum PricklyVineSource
{
    Cast,
    SpiritRefund,
    FluttercallJubilee,
    UnrelentingThicket,
}

public sealed class PricklyVine
{
    internal PricklyVine(int spawn, PricklyVineSource source)
    {
        Spawn = spawn;
        Source = source;
        Wither = spawn + SylvieKit.PricklyVineSpawnToWitherMs;
    }

    public int Spawn { get; }

    public PricklyVineSource Source { get; }

    public int Wither { get; private set; }

    public int Destroy => Wither + SylvieKit.PricklyVineWitherToDestroyMs;

    /// <summary>True once an Enfeebling Rootsap cast has commanded this vine.</summary>
    public bool Commanded { get; private set; }

    public bool IsAliveAt(int timestamp) => Spawn <= timestamp && timestamp < Destroy;

    internal void Command(int wither)
    {
        Commanded = true;
        Wither = wither;
    }
}
