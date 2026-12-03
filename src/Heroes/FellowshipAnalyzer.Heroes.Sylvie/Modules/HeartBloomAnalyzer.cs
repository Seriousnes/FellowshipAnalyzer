using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common.Spells.Sylvie;
using FellowshipAnalyzer.Core.Events;

using SylvieTalents = FellowshipAnalyzer.Core.Common.Spells.SylvieTalents;

namespace FellowshipAnalyzer.Heroes.Sylvie.Modules;

[ForPull(PullKind.Single | PullKind.Multi)]
[Dependency<BlueyTracker>]
public sealed partial class HeartBloomAnalyzer : Analyzer
{
    private readonly List<HeartBloomCapture> _casts = [];

    private List<HeartBloomCast> Result => field ??= Compute();

    public List<HeartBloomCast> Casts => Result;

    public int CastCount => Result.Count;

    public int CastsWithBlueyOnAlly => Result.Count(cast => cast.BlueyOnAlly);

    public int CastsWithoutBluey => Result.Count(cast => !cast.BlueyAssigned);

    /// <summary>Share of Flutterfly Healing each Heart Bloom stores for the selected player's talents.</summary>
    public double StoredShare => SylvieKit.HeartBloomStoredShare(Owner.SelectedCombatant.HasTalent(SylvieTalents.FlowerPower));

    public long TotalStored => Result.Sum(cast => cast.Stored);

    public long TotalReleased => Result.Sum(cast => cast.TotalHealing);

    public int TotalReleases => Result.Sum(cast => cast.Releases);

    public int TotalExpectedReleases => Result.Sum(cast => cast.ExpectedReleases);

    public int FullyReleasedCasts => Result.Count(cast => cast.ReleasedInFull);

    [On<HealEvent>(By = Actor.Player, Spells = new[]
    {
        nameof(Spells.FluttercallHealHot),
        nameof(Spells.FluttercallRestoreLife),
        nameof(Spells.FluttercallRestoreLifeHot),
    })]
    private void OnFlutterflyHeal(HealEvent healEvent)
    {
        foreach (var capture in _casts.Where(capture => capture.Stores(healEvent.Timestamp)))
        {
            capture.Feed(healEvent.Amount, healEvent.Overheal ?? 0);
        }
    }

    [On<CastEvent>(By = Actor.Player, Spell = nameof(Spells.HeartBloom))]
    private void OnHeartBloomCast(CastEvent castEvent)
    {
        var posting = BlueyTracker.PostingAt(castEvent.Timestamp);

        _casts.Add(new HeartBloomCapture
        {
            Timestamp = castEvent.Timestamp,
            BlueyAssigned = posting is not null,
            BlueyOnAlly = posting is { OnSylvie: false },
            LastPulseAt = castEvent.Timestamp,
            NextPulseAt = castEvent.Timestamp + SylvieKit.HeartBloomTickIntervalMs,
        });
    }

    [On<HealEvent>(By = Actor.Player, Spell = nameof(Spells.HeartBloom))]
    private void OnHeartBloomHeal(HealEvent healEvent)
    {
        var bloom = ReleasingBloom(healEvent.Timestamp);
        if (bloom is null) return;

        bloom.Record(healEvent.Timestamp, healEvent.Amount, healEvent.Overheal ?? 0);
        bloom.Pulsed(healEvent.Timestamp);
    }

    /// <summary>
    /// The cast whose Heart Bloom released the pulse at <paramref name="timestamp"/>. With two charges two
    /// Heart Blooms are active at once. The releasing bloom is the active bloom with the least time between
    /// <paramref name="timestamp"/> and its last or next expected release. On a tie it is the bloom with no release
    /// recorded for that instant, then the older bloom. Each observed release re-anchors that bloom's next expected
    /// release one tick interval later.
    /// After every bloom has withered, the releasing bloom is the latest cast's.
    /// </summary>
    private HeartBloomCapture? ReleasingBloom(int timestamp)
    {
        var alive = _casts.Where(capture => capture.IsAlive(timestamp)).ToList();

        foreach (var capture in alive)
        {
            capture.AdvanceTo(timestamp);
        }

        return alive.Count > 0
            ? alive
                .OrderBy(capture => capture.PulseOffset(timestamp))
                .ThenBy(capture => capture.HasReleasedAt(timestamp))
                .First()
            : _casts.LastOrDefault();
    }

    private List<HeartBloomCast> Compute()
    {
        var storedShare = StoredShare;

        return
        [
            .. _casts.Select(capture => new HeartBloomCast(
                capture.Timestamp,
                capture.FedEffective,
                capture.FedOverheal,
                capture.BlueyAssigned,
                capture.BlueyOnAlly,
                capture.ReleaseInstants.Count,
                capture.ExpectedReleases(Pull.EndTime),
                capture.Effective,
                capture.Overheal,
                storedShare))
        ];
    }

    private sealed class HeartBloomCapture
    {
        public int Timestamp { get; init; }
        public bool BlueyAssigned { get; init; }
        public bool BlueyOnAlly { get; init; }
        public int LastPulseAt { get; set; }
        public int NextPulseAt { get; set; }
        public long FedEffective { get; private set; }
        public long FedOverheal { get; private set; }
        public long Effective { get; private set; }
        public long Overheal { get; private set; }
        public HashSet<int> ReleaseInstants { get; } = [];

        private static int TickIntervalMs => SylvieKit.HeartBloomTickIntervalMs;

        public bool Stores(int timestamp) =>
            Timestamp <= timestamp && timestamp - Timestamp <= SylvieKit.HeartBloomDurationMs;

        public bool IsAlive(int timestamp) =>
            Timestamp <= timestamp && timestamp - Timestamp <= SylvieKit.HeartBloomDurationMs + (TickIntervalMs / 2);

        public void Feed(long effective, long overheal)
        {
            FedEffective += effective;
            FedOverheal += overheal;
        }

        public int ExpectedReleases(int pullEnd) =>
            Math.Max(0, Math.Min(Timestamp + SylvieKit.HeartBloomDurationMs, pullEnd) - Timestamp) / TickIntervalMs;

        public void Record(int timestamp, long effective, long overheal)
        {
            Effective += effective;
            Overheal += overheal;
            ReleaseInstants.Add(ReleaseIndex(timestamp));
        }

        public bool HasReleasedAt(int timestamp) => ReleaseInstants.Contains(ReleaseIndex(timestamp));

        private int ReleaseIndex(int timestamp) =>
            (int)Math.Round((timestamp - Timestamp) / (double)TickIntervalMs, MidpointRounding.AwayFromZero);

        public void AdvanceTo(int timestamp)
        {
            while (NextPulseAt + (TickIntervalMs / 2) < timestamp)
            {
                LastPulseAt = NextPulseAt;
                NextPulseAt += TickIntervalMs;
            }
        }

        public int PulseOffset(int timestamp) =>
            Math.Min(Math.Abs(timestamp - LastPulseAt), Math.Abs(timestamp - NextPulseAt));

        public void Pulsed(int timestamp)
        {
            if (Math.Abs(timestamp - NextPulseAt) > Math.Abs(timestamp - LastPulseAt)) return;

            LastPulseAt = timestamp;
            NextPulseAt = timestamp + TickIntervalMs;
        }
    }
}

public sealed record HeartBloomCast(
    int Timestamp,
    long FlutterflyEffective,
    long FlutterflyOverheal,
    bool BlueyAssigned,
    bool BlueyOnAlly,
    int Releases,
    int ExpectedReleases,
    long Effective,
    long Overheal,
    double StoredShare)
{
    /// <summary>Flutterfly Healing done while this Heart Bloom was alive, overheal included.</summary>
    public long FlutterflyFed => FlutterflyEffective + FlutterflyOverheal;

    /// <summary>Healing stored over this Heart Bloom's life: <see cref="FlutterflyFed"/> times <see cref="StoredShare"/>, rounded to a whole number.</summary>
    public long Stored => (long)Math.Round(FlutterflyFed * StoredShare);

    public long TotalHealing => Effective + Overheal;

    public double OverhealShare => TotalHealing > 0 ? Overheal / (double)TotalHealing : 0;

    public bool ReleasedInFull => Releases >= ExpectedReleases;
}
