using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common.Spells.Sylvie;
using FellowshipAnalyzer.Core.Events;

namespace FellowshipAnalyzer.Heroes.Sylvie.Modules;

[ForPull(PullKind.Single | PullKind.Multi)]
[Dependency<PricklyVineTracker>]
public sealed partial class PricklyVineAnalyzer : Analyzer
{
    private readonly List<(int Timestamp, long Amount)> _flutterflyHeals = [];

    private int _vineCasts;

    private Computed Result => field ??= Compute();

    /// <summary>Prickly Vine casts in the pull.</summary>
    public int VineCasts => _vineCasts;

    /// <summary>Prickly Vines spawned in the pull, from every source.</summary>
    public int VinesSpawned => SpawnedInPull.Count();

    public double AverageLiveVines => Result.AverageVines;

    public int PeakLiveVines => Result.PeakVines;

    public int NoVineMs => Result.NoVineMs;

    public double NoVineShare => PullDurationMs > 0 ? NoVineMs / (double)PullDurationMs : 0;

    public int PullDurationMs => Math.Max(0, Pull.EndTime - Pull.StartTime);

    /// <summary>Time-weighted mean Flutterfly Healing increase from live Prickly Vines over the pull, as a fraction.</summary>
    public double AverageFlutterflyHealingBonus => SylvieKit.FlutterflyHealPerVine * AverageLiveVines;

    /// <summary>Effective Flutterfly Healing in the pull that the live Prickly Vines added.</summary>
    public long FlutterflyHealingAdded => Result.HealingAdded;

    /// <summary>Prickly Vines spawned in the pull by <paramref name="source"/>.</summary>
    public int VinesSpawnedBy(PricklyVineSource source) => SpawnedInPull.Count(vine => vine.Source == source);

    private IEnumerable<PricklyVine> SpawnedInPull =>
        PricklyVineTracker.Vines.Where(vine => vine.Spawn >= Pull.StartTime && vine.Spawn <= Pull.EndTime);

    [On<CastEvent>(By = Actor.Player, Spell = nameof(Spells.PricklyVine))]
    private void OnVineCast() => _vineCasts++;

    [On<HealEvent>(By = Actor.Player, Spells = new[]
    {
        nameof(Spells.FluttercallHealHot),
        nameof(Spells.FluttercallRestoreLife),
        nameof(Spells.FluttercallRestoreLifeHot),
    })]
    private void OnFlutterflyHeal(HealEvent healEvent) => _flutterflyHeals.Add((healEvent.Timestamp, healEvent.Amount));

    private Computed Compute()
    {
        var added = 0d;
        foreach (var (timestamp, amount) in _flutterflyHeals)
            added += amount * (1 - (1 / (1 + (SylvieKit.FlutterflyHealPerVine * PricklyVineTracker.LiveAt(timestamp)))));

        var healingAdded = (long)Math.Round(added);

        if (PullDurationMs == 0) return new Computed(0, 0, 0, healingAdded);

        var changes = new List<(int Timestamp, int Delta)>();
        foreach (var vine in PricklyVineTracker.Vines)
        {
            if (vine.Destroy <= Pull.StartTime || vine.Spawn >= Pull.EndTime) continue;

            changes.Add((Math.Max(vine.Spawn, Pull.StartTime), 1));
            changes.Add((Math.Min(vine.Destroy, Pull.EndTime), -1));
        }

        changes.Sort(static (left, right) =>
            left.Timestamp != right.Timestamp ? left.Timestamp.CompareTo(right.Timestamp) : left.Delta.CompareTo(right.Delta));

        var live = 0;
        var peak = 0;
        var noVineMs = 0;
        long weighted = 0;
        var cursor = Pull.StartTime;

        foreach (var (timestamp, delta) in changes)
        {
            var elapsed = timestamp - cursor;
            if (elapsed > 0)
            {
                weighted += (long)live * elapsed;
                if (live == 0) noVineMs += elapsed;
                cursor = timestamp;
            }

            live += delta;
            peak = Math.Max(peak, live);
        }

        var tail = Pull.EndTime - cursor;
        if (tail > 0)
        {
            weighted += (long)live * tail;
            if (live == 0) noVineMs += tail;
        }

        return new Computed(weighted / (double)PullDurationMs, peak, noVineMs, healingAdded);
    }

    private sealed record Computed(double AverageVines, int PeakVines, int NoVineMs, long HealingAdded);
}
