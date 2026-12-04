using FellowshipAnalyzer.Core.Common.Spells;
using FellowshipAnalyzer.Core.Events;

namespace FellowshipAnalyzer.Core.Analysis;

/// <summary>
/// The player's interrupt casts in a pull, and which of them interrupted a spell. An interrupt cast
/// is a cast of an ability whose <see cref="Spell.InterruptsSpell"/> is <c>true</c>. It interrupted a
/// spell when an <see cref="InterruptEvent"/> from the player follows it within
/// <see cref="InterruptWindowMs"/>.
/// </summary>
[ForPull(PullKind.Single | PullKind.Multi)]
public sealed partial class InterruptAnalyzer : Analyzer
{
    /// <summary>
    /// Milliseconds after an interrupt cast in which an <see cref="InterruptEvent"/> from the player
    /// marks that cast as interrupting a spell. The event follows its cast by 0 to 1 milliseconds.
    /// </summary>
    public const int InterruptWindowMs = 20;

    private readonly List<CastCapture> _casts = [];

    private List<InterruptCast> Result => field ??= [.. _casts.Select(static capture => new InterruptCast(capture.Ability, capture.Timestamp, capture.InterruptedSpell))];

    /// <summary>Every interrupt cast this pull, in time order.</summary>
    public List<InterruptCast> Casts => Result;

    /// <summary>Interrupt casts this pull that interrupted a spell.</summary>
    public int Interrupted => Result.Count(static cast => cast.InterruptedSpell);

    /// <summary>Share (0-1) of this pull's interrupt casts that interrupted a spell; 0 with no interrupt cast.</summary>
    public double InterruptedShare => Result.Count > 0 ? Interrupted / (double)Result.Count : 0;

    private static bool IsInterrupt(Ability ability) => SpellRegistry.MaybeGet(ability.Id)?.InterruptsSpell == true;

    [On<CastEvent>(By = Actor.Player)]
    private void OnCast(CastEvent castEvent)
    {
        if (!IsInterrupt(castEvent.Ability)) return;

        _casts.Add(new CastCapture(castEvent.Ability, castEvent.Timestamp));
    }

    [On<InterruptEvent>(By = Actor.Player)]
    private void OnInterrupt(InterruptEvent interruptEvent)
    {
        for (var i = _casts.Count - 1; i >= 0; i--)
        {
            var capture = _casts[i];
            if (interruptEvent.Timestamp - capture.Timestamp > InterruptWindowMs) return;
            if (capture.InterruptedSpell || capture.Timestamp > interruptEvent.Timestamp) continue;

            capture.InterruptedSpell = true;
            return;
        }
    }

    private sealed class CastCapture(Ability ability, int timestamp)
    {
        public Ability Ability { get; } = ability;
        public int Timestamp { get; } = timestamp;
        public bool InterruptedSpell { get; set; }
    }
}

/// <summary>One interrupt cast.</summary>
/// <param name="Ability">The interrupt ability cast.</param>
/// <param name="Timestamp">The cast's timestamp in milliseconds.</param>
/// <param name="InterruptedSpell">Whether the cast interrupted a spell.</param>
public sealed record InterruptCast(Ability Ability, int Timestamp, bool InterruptedSpell);
