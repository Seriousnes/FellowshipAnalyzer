using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common;
using FellowshipAnalyzer.Core.Common.Spells.Ardeos;
using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Heroes.Ardeos.Core;

namespace FellowshipAnalyzer.Heroes.Ardeos.Modules;

[ForPull(PullKind.Single | PullKind.Multi)]
[Dependency<ArdeosDotTracker>]
public sealed partial class ArdeosDotUptimeAnalyzer : DotUptimeAnalyzer, IArdeosDotAnalyzer
{
    protected override List<Dot> Dots => ArdeosDotTracker.Dots;

    public int PullDurationMs => Math.Max(0, Pull.EndTime - Pull.StartTime);

    [On<ApplyDebuffEvent>(By = Actor.Player, Spells = [nameof(Spells.EngulfingFlamesDot), nameof(Spells.SearingBlazeDot), nameof(Spells.FireFrogsDot), nameof(Spells.IncinerateDot), nameof(Spells.FireBallDot), nameof(Spells.ApocalypseDot)])]
    private void OnApplied(ApplyDebuffEvent e) => OpenWindow(e);

    [On<RefreshDebuffEvent>(By = Actor.Player, Spells = [nameof(Spells.EngulfingFlamesDot), nameof(Spells.SearingBlazeDot), nameof(Spells.FireFrogsDot), nameof(Spells.IncinerateDot), nameof(Spells.FireBallDot), nameof(Spells.ApocalypseDot)])]
    private void OnRefreshed(RefreshDebuffEvent e) => OpenWindow(e);

    [On<RemoveDebuffEvent>(By = Actor.Player, Spells = [nameof(Spells.EngulfingFlamesDot), nameof(Spells.SearingBlazeDot), nameof(Spells.FireFrogsDot), nameof(Spells.IncinerateDot), nameof(Spells.FireBallDot), nameof(Spells.ApocalypseDot)])]
    private void OnRemoved(RemoveDebuffEvent e) => CloseWindow(e);

    [On<ApplyDebuffStackEvent>(By = Actor.Player, Spells = [nameof(Spells.EngulfingFlamesDot), nameof(Spells.SearingBlazeDot), nameof(Spells.FireFrogsDot), nameof(Spells.IncinerateDot), nameof(Spells.FireBallDot), nameof(Spells.ApocalypseDot)])]
    private void OnStackApplied(ApplyDebuffStackEvent e) => ObserveStacks(e);

    [On<RemoveDebuffStackEvent>(By = Actor.Player, Spells = [nameof(Spells.EngulfingFlamesDot), nameof(Spells.SearingBlazeDot), nameof(Spells.FireFrogsDot), nameof(Spells.IncinerateDot), nameof(Spells.FireBallDot), nameof(Spells.ApocalypseDot)])]
    private void OnStackRemoved(RemoveDebuffStackEvent e) => ObserveStacks(e);

    [On<DamageEvent>(By = Actor.Player, Spells = [nameof(Spells.EngulfingFlamesDot), nameof(Spells.SearingBlazeDot), nameof(Spells.FireFrogsDot), nameof(Spells.IncinerateDot), nameof(Spells.FireBallDot), nameof(Spells.ApocalypseDot)])]
    private void OnTicked(DamageEvent e) => ObserveTarget(e);
}
