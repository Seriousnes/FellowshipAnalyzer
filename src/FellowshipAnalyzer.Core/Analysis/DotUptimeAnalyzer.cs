using FellowshipAnalyzer.Core.Common;
using FellowshipAnalyzer.Core.Events;

namespace FellowshipAnalyzer.Core.Analysis;

/// <summary>
/// Measures how continuously each of a set of damage-over-time effects stayed on its primary target,
/// the multi-effect counterpart to <see cref="DebuffUptimeAnalyzer"/>. Each effect keeps its own
/// <see cref="AuraWindowLedger"/> and picks its own primary target - the one with the most
/// active time - so a transient add never dilutes the boss uptime and two effects maintained on
/// different targets are both read honestly.
/// <para>
/// Derive a per-hero analyzer from this, keep <c>[ForPull]</c> and the surface marker interface on
/// the leaf, and declare the effects' own <c>[On&lt;&gt;]</c> handlers there: apply and refresh call
/// <see cref="OpenWindow"/>, remove calls <see cref="CloseWindow"/>, stack changes call
/// <see cref="ObserveStacks"/>, and every other event an effect drives on its target (ticks) calls
/// <see cref="ObserveTarget"/>. Each takes the event and files it under whichever effect in
/// <see cref="Dots"/> its ability id names, so an event for an untracked ability is ignored.
/// </para>
/// <para>
/// A <see cref="StackMethod.ConcurrentInstances"/> effect keeps its window on a target open until every
/// instance applied there is removed. Each <see cref="DotUptime"/> also has the primary target's
/// <see cref="DotUptime.Applications"/> and <see cref="DotUptime.StackSamples"/>, and the effect's
/// active time across every target in <see cref="DotUptime.PackActiveMs"/> and
/// <see cref="DotUptime.PackUptime"/>.
/// </para>
/// </summary>
public abstract class DotUptimeAnalyzer : Analyzer
{
    private readonly Dictionary<int, DotState> _states = [];

    /// <summary>The effects this analyzer measures, in the order results are reported.</summary>
    protected abstract List<Dot> Dots { get; }

    private List<DotUptime> Result => field ??= Compute();

    /// <summary>One <see cref="DotUptime"/> per effect in <see cref="Dots"/> order.</summary>
    public List<DotUptime> Uptimes => Result;

    /// <summary>The <see cref="DotUptime"/> for <paramref name="dot"/>.</summary>
    /// <exception cref="InvalidOperationException"><paramref name="dot"/> is not one of <see cref="Dots"/>.</exception>
    public DotUptime For(Dot dot)
    {
        foreach (var uptime in Result)
        {
            if (uptime.Dot.EffectId == dot.EffectId) return uptime;
        }

        throw new InvalidOperationException($"'{dot.Effect.Name}' is not measured by {GetType().Name}.");
    }

    /// <summary>
    /// Opens a window on the event's target unless one is already open, and records one
    /// <see cref="DotApplication"/>. Call from apply and refresh handlers. A
    /// <see cref="StackMethod.ConcurrentInstances"/> effect counts one more instance on the target for
    /// each apply event.
    /// </summary>
    protected void OpenWindow<TEvent>(TEvent e) where TEvent : Event, IAbilityEvent, IHasTargetWithInstanceEvent
    {
        if (StateFor(e.Ability.Id) is not { } state) return;

        var target = state.TargetFor(AuraWindowLedger.KeyOf(e));
        var buff = e as BuffEvent;
        var duration = buff?.Duration;
        var refreshEvent = e is RefreshDebuffEvent or RefreshBuffEvent;
        var concurrent = state.Dot.StackMethod == StackMethod.ConcurrentInstances;
        var refresh = !concurrent && (target.Open || refreshEvent);
        int? appliedBy = buff is { ExtraAbilityGameId.Value: not 0 and var applier } ? applier : null;

        if (refresh)
        {
            var fresh = state.FreshDurationMs;
            int? carried = duration is { } refreshed && fresh is { } freshDuration
                ? Math.Max(0, refreshed - freshDuration)
                : null;
            int? untilExpectedEnd = target.ExpectedEnd is { } end ? end - e.Timestamp : null;
            int? remaining = carried is null && untilExpectedEnd is null
                ? null
                : Math.Max(0, Math.Max(carried ?? 0, untilExpectedEnd ?? 0));
            var reachedLimit = carried is > 0
                && fresh is { } limitBase
                && carried >= (int)Math.Round(EffectRefresh.DurationCarryOverLimit * limitBase);

            target.Applications.Add(new DotApplication(e.Timestamp, appliedBy, true, null, carried, remaining, reachedLimit));
        }
        else
        {
            int? gap = target.Open ? null : target.LastClosed is { } closed ? e.Timestamp - closed : null;
            state.FreshDurationMs = duration;
            target.Applications.Add(new DotApplication(e.Timestamp, appliedBy, false, gap, null, null, false));

            if (state.Dot.StackMethod == StackMethod.Stacking)
                target.StackSamples.Add(new DotStackSample(e.Timestamp, 1));
        }

        if (concurrent && (!refreshEvent || target.OpenInstances == 0))
            target.OpenInstances++;

        target.Open = true;
        target.ExpectedEnd = buff?.ExpectedEnd;
        state.Ledger.Open(e, e.Timestamp);
    }

    /// <summary>
    /// Closes the window open on the event's target, if any. Call from remove handlers. A
    /// <see cref="StackMethod.ConcurrentInstances"/> effect closes the window only when the last instance
    /// on the target is removed.
    /// </summary>
    protected void CloseWindow<TEvent>(TEvent e) where TEvent : Event, IAbilityEvent, IHasTargetWithInstanceEvent
    {
        if (StateFor(e.Ability.Id) is not { } state) return;

        var target = state.TargetFor(AuraWindowLedger.KeyOf(e));

        if (state.Dot.StackMethod == StackMethod.ConcurrentInstances && target.OpenInstances > 1)
        {
            target.OpenInstances--;
            state.Ledger.Observe(e, e.Timestamp);
            return;
        }

        if (target.Open)
        {
            target.LastClosed = e.Timestamp;
            if (state.Dot.StackMethod == StackMethod.Stacking)
                target.StackSamples.Add(new DotStackSample(e.Timestamp, 0));
        }

        target.OpenInstances = 0;
        target.Open = false;
        target.ExpectedEnd = null;
        state.Ledger.Close(e, e.Timestamp);
    }

    /// <summary>
    /// Records the event's stack count on its target as a <see cref="DotStackSample"/>, without opening or
    /// closing anything. Call from stack-change handlers.
    /// </summary>
    protected void ObserveStacks<TEvent>(TEvent e) where TEvent : Event, IAbilityEvent, IHasTargetWithInstanceEvent, IBuffStackEvent
    {
        if (StateFor(e.Ability.Id) is not { } state) return;

        state.TargetFor(AuraWindowLedger.KeyOf(e)).StackSamples.Add(new DotStackSample(e.Timestamp, e.Stack));
        state.Ledger.Observe(e, e.Timestamp);
    }

    /// <summary>
    /// Records that the event's target was still in the log, without opening or closing anything, so
    /// a window left open at pull end closes at the last moment its target is known to have existed.
    /// </summary>
    protected void ObserveTarget<TEvent>(TEvent e) where TEvent : Event, IAbilityEvent, IHasTargetWithInstanceEvent
    {
        if (StateFor(e.Ability.Id) is { } state)
            state.Ledger.Observe(e, e.Timestamp);
    }

    private DotState? StateFor(int abilityId)
    {
        foreach (var dot in Dots)
        {
            if (dot.EffectId != abilityId) continue;

            if (!_states.TryGetValue(abilityId, out var state))
                _states[abilityId] = state = new DotState(dot);
            return state;
        }
        return null;
    }

    private List<DotUptime> Compute()
    {
        var duration = Pull.EndTime - Pull.StartTime;
        var enemyMs = EnemyMs();
        var results = new List<DotUptime>(Dots.Count);

        foreach (var dot in Dots)
        {
            if (!_states.TryGetValue(dot.EffectId, out var state))
            {
                results.Add(new DotUptime(dot, null, [], 0d, 0, 0) { PackUptime = enemyMs is null ? null : 0d });
                continue;
            }

            var byTarget = state.Ledger.Build();

            var candidates = byTarget
                .Select(entry => (Unit: entry.Key, entry.Value, Active: AuraWindowLedger.ActiveMs(entry.Value)))
                .Where(candidate => candidate.Active > 0)
                .OrderByDescending(candidate => candidate.Active)
                .ThenBy(candidate => candidate.Value[0].Start)
                .ThenBy(candidate => candidate.Unit.ActorId)
                .ToList();

            long packActive = 0;
            foreach (var (_, windows, _) in candidates)
                packActive += AuraWindowLedger.ActiveMs(ClampToPull(windows));

            double? packUptime = enemyMs is { } enemies ? Math.Min(1d, packActive / (double)enemies) : null;

            if (candidates.Count == 0)
            {
                results.Add(new DotUptime(dot, null, [], 0d, 0, 0) { PackUptime = packUptime });
                continue;
            }

            var (unit, primaryWindows, active) = candidates[0];

            var gapCount = 0;
            var totalGapMs = 0;
            for (var i = 1; i < primaryWindows.Count; i++)
            {
                var gap = primaryWindows[i].Start - primaryWindows[i - 1].End;
                if (gap <= 0) continue;

                gapCount++;
                totalGapMs += gap;
            }

            var uptime = duration > 0 ? Math.Min(1d, active / (double)duration) : 0d;
            var target = state.Targets.GetValueOrDefault(unit);
            var samples = target?.StackSamples ?? [];

            results.Add(new DotUptime(dot, unit, primaryWindows, uptime, gapCount, totalGapMs)
            {
                Applications = target?.Applications ?? [],
                StackSamples = samples,
                PeakStacks = samples.Count == 0 ? 0 : samples.Max(sample => sample.Stacks),
                AverageStacks = AverageStacks(primaryWindows, samples),
                Targets = candidates.Count,
                PackApplications = [.. state.Targets.Values
                    .SelectMany(entry => entry.Applications)
                    .OrderBy(application => application.Timestamp)],
                PackActiveMs = packActive,
                PackUptime = packUptime,
            });
        }

        return results;
    }

    private long? EnemyMs()
    {
        if (Owner.Enemies is not { } enemies) return null;

        long total = 0;
        foreach (var band in enemies.AliveBetween(Pull, Pull.StartTime, Pull.EndTime))
            total += (long)band.Alive * band.Duration;

        return total > 0 ? total : null;
    }

    private List<AuraWindow> ClampToPull(List<AuraWindow> windows)
    {
        var clamped = new List<AuraWindow>(windows.Count);
        foreach (var window in windows)
        {
            var start = Math.Max(window.Start, Pull.StartTime);
            var end = Math.Min(window.End, Pull.EndTime);
            if (end > start) clamped.Add(new AuraWindow(start, end));
        }
        return clamped;
    }

    private static double AverageStacks(List<AuraWindow> windows, List<DotStackSample> samples)
    {
        if (samples.Count == 0) return 0d;

        double weighted = 0;
        long active = 0;
        foreach (var window in windows)
        {
            if (window.Duration <= 0) continue;

            var current = 0;
            var cursor = window.Start;
            foreach (var sample in samples)
            {
                if (sample.Timestamp <= window.Start)
                {
                    current = sample.Stacks;
                    continue;
                }
                if (sample.Timestamp >= window.End) break;

                weighted += (double)current * (sample.Timestamp - cursor);
                cursor = sample.Timestamp;
                current = sample.Stacks;
            }

            weighted += (double)current * (window.End - cursor);
            active += window.Duration;
        }

        return active > 0 ? weighted / active : 0d;
    }

    private sealed class DotState(Dot dot)
    {
        public Dot Dot { get; } = dot;

        public AuraWindowLedger Ledger { get; } = new();

        public Dictionary<UnitKey, TargetState> Targets { get; } = [];

        public int? FreshDurationMs { get; set; }

        public TargetState TargetFor(UnitKey key)
        {
            if (!Targets.TryGetValue(key, out var target))
                Targets[key] = target = new TargetState();
            return target;
        }
    }

    private sealed class TargetState
    {
        public bool Open { get; set; }

        public int OpenInstances { get; set; }

        public int? LastClosed { get; set; }

        public int? ExpectedEnd { get; set; }

        public List<DotApplication> Applications { get; } = [];

        public List<DotStackSample> StackSamples { get; } = [];
    }
}

/// <summary>
/// How continuously one effect was active on its primary target.
/// </summary>
/// <param name="Dot">The effect measured.</param>
/// <param name="PrimaryTarget">The target every figure here is taken against, or <c>null</c> when the
/// effect was never applied.</param>
/// <param name="Windows">That target's windows, in encounter order.</param>
/// <param name="Uptime">Share of the pull (0-1) the effect was active on the primary target.</param>
/// <param name="GapCount">Gaps between <paramref name="Windows"/>.</param>
/// <param name="TotalGapMs">Milliseconds the effect was off the primary target between its windows.</param>
public sealed record DotUptime(
    Dot Dot,
    UnitKey? PrimaryTarget,
    List<AuraWindow> Windows,
    double Uptime,
    int GapCount,
    int TotalGapMs)
{
    /// <summary>Every application on the primary target, in encounter order.</summary>
    public List<DotApplication> Applications { get; init; } = [];

    /// <summary>The primary target's stack count after each change, in encounter order.</summary>
    public List<DotStackSample> StackSamples { get; init; } = [];

    /// <summary>The largest stack count in <see cref="StackSamples"/>, or 0 with no samples.</summary>
    public int PeakStacks { get; init; }

    /// <summary>
    /// The primary target's stack count averaged over the time in <see cref="Windows"/>, or 0 with no
    /// samples or no active time.
    /// </summary>
    public double AverageStacks { get; init; }

    /// <summary>Enemies the effect was active on during the pull.</summary>
    public int Targets { get; init; }

    /// <summary>Every application on every target, in encounter order.</summary>
    public List<DotApplication> PackApplications { get; init; } = [];

    /// <summary>
    /// Milliseconds the effect was active, summed over every target. Each target's windows are clamped
    /// to the pull, and overlap on one target counts once.
    /// </summary>
    public long PackActiveMs { get; init; }

    /// <summary>
    /// <see cref="PackActiveMs"/> over the time every enemy of the pull was alive, summed per enemy, capped
    /// at 1. <c>null</c> when the parser has no enemy population or no enemy was alive.
    /// </summary>
    public double? PackUptime { get; init; }

    /// <summary>The applications in <see cref="Applications"/> that refreshed a running effect.</summary>
    public IEnumerable<DotApplication> Refreshes => Applications.Where(application => application.Refresh);

    /// <summary>
    /// The refreshes in <see cref="Applications"/> with <see cref="DotApplication.ClippedEarly"/>. Empty
    /// unless <see cref="Dot"/> has <see cref="StackMethod.Refresh"/>.
    /// </summary>
    public IEnumerable<DotApplication> EarlyClips =>
        Dot.StackMethod == StackMethod.Refresh
            ? Applications.Where(application => application.ClippedEarly)
            : [];

    /// <summary>The applications in <see cref="Applications"/> made after the effect was off the target.</summary>
    public IEnumerable<DotApplication> LateReapplications => Applications.Where(application => application.GapMs > 0);
}

/// <summary>
/// One apply or refresh of an effect on one target.
/// </summary>
/// <param name="Timestamp">When the effect was applied.</param>
/// <param name="AppliedBy">The id of the ability that applied the effect, comparable with
/// <c>Spell.FSLID</c>, or <c>null</c> when the log names none.</param>
/// <param name="Refresh">The effect was already running on the target. Always <c>false</c> for a
/// <see cref="StackMethod.ConcurrentInstances"/> effect.</param>
/// <param name="GapMs">On an application with <paramref name="Refresh"/> <c>false</c>, the milliseconds
/// since the effect was last removed from the target. <c>null</c> on a refresh, on the first application
/// on the target, and while another instance is running there.</param>
/// <param name="CarriedMs">On a refresh, the milliseconds the refreshed duration exceeds the fresh
/// duration by, floored at 0. <c>null</c> when either duration is absent.</param>
/// <param name="RemainingMs">On a refresh, the least time the effect had left: the larger of
/// <paramref name="CarriedMs"/> and the time to the previous application's expected end, floored at 0.
/// <c>null</c> when neither is known.</param>
/// <param name="ReachedCarryOverLimit">On a refresh, <paramref name="CarriedMs"/> is at least
/// <see cref="EffectRefresh.DurationCarryOverLimit"/> of the fresh duration.</param>
public sealed record DotApplication(
    int Timestamp,
    int? AppliedBy,
    bool Refresh,
    int? GapMs,
    int? CarriedMs,
    int? RemainingMs,
    bool ReachedCarryOverLimit)
{
    /// <summary>
    /// Milliseconds of <see cref="RemainingMs"/> the refresh removes beyond <see cref="CarriedMs"/>,
    /// floored at 0. 0 when either is <c>null</c>.
    /// </summary>
    public int LostMs => RemainingMs is { } remaining && CarriedMs is { } carried ? Math.Max(0, remaining - carried) : 0;

    /// <summary>
    /// A refresh that reached <see cref="EffectRefresh.DurationCarryOverLimit"/> or removed time from the
    /// effect.
    /// </summary>
    public bool ClippedEarly => Refresh && (ReachedCarryOverLimit || LostMs > 0);
}

/// <summary>
/// An effect's stack count on one target at one instant.
/// </summary>
/// <param name="Timestamp">When the stack count changed.</param>
/// <param name="Stacks">The stack count after the change.</param>
public sealed record DotStackSample(int Timestamp, int Stacks);
