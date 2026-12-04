using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common.Spells.Sylvie;
using FellowshipAnalyzer.Core.Events;

using SylvieTalents = FellowshipAnalyzer.Core.Common.Spells.SylvieTalents;

namespace FellowshipAnalyzer.Heroes.Sylvie.Modules;

[ForPull(PullKind.Single | PullKind.Multi)]
[Dependency<BlueyTracker>]
[Dependency<StatTracker>]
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

    public int TotalReleases => Result.Sum(cast => cast.Releases.Count);

    public int TotalExpectedReleases => Result.Sum(cast => cast.ExpectedReleases);

    public int FullyReleasedCasts => Result.Count(cast => cast.ReleasedInFull);

    /// <summary>
    /// Factor The Mystic gives a Heart Bloom release at the Spirit the player has during dispatch, and 1 without
    /// the blessing. Heart Bloom is a POWER ability.
    /// </summary>
    private double PowerScaler => 1 + TheMystic.PowerAt(Owner.SelectedCombatant, StatTracker.CurrentSpiritPercentage);

    [On<HealEvent>(By = Actor.Player, Spells = new[]
    {
        nameof(Spells.FluttercallHealHot),
        nameof(Spells.FluttercallRestoreLife),
        nameof(Spells.FluttercallRestoreLifeHot),
    })]
    private void OnFlutterflyHeal(HealEvent healEvent)
    {
        var storedShare = StoredShare;

        foreach (var capture in _casts.Where(capture => capture.Stores(healEvent.Timestamp)))
        {
            capture.Feed(healEvent.Timestamp, healEvent.Amount, healEvent.Overheal ?? 0, storedShare);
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

        bloom.Record(healEvent.Timestamp, healEvent.Amount, healEvent.Overheal ?? 0, PowerScaler);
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
        var increasedReleases = Owner.SelectedCombatant.HasTalent(SylvieTalents.InBloom) ? SylvieKit.InBloomReleases : 0;

        return
        [
            .. _casts.Select(capture => new HeartBloomCast(
                capture.Timestamp,
                capture.FedEffective,
                capture.FedOverheal,
                capture.BlueyAssigned,
                capture.BlueyOnAlly,
                capture.Releases(storedShare, increasedReleases),
                capture.ExpectedReleases(Pull.EndTime),
                storedShare))
        ];
    }

    private sealed class HeartBloomCapture
    {
        /// <summary>
        /// The most time between the heals of one release, and the most a release on a tick is later than that tick.
        /// </summary>
        private const int ReleaseSpreadMs = 100;

        private readonly List<ReleaseCapture> _releases = [];

        public int Timestamp { get; init; }
        public bool BlueyAssigned { get; init; }
        public bool BlueyOnAlly { get; init; }
        public int LastPulseAt { get; set; }
        public int NextPulseAt { get; set; }
        public long FedEffective { get; private set; }
        public long FedOverheal { get; private set; }

        /// <summary>Time of the heal with which the bloom first had enough stored for a release.</summary>
        public int? FirstStoredAt { get; private set; }

        private static int TickIntervalMs => SylvieKit.HeartBloomTickIntervalMs;

        private long Fed => FedEffective + FedOverheal;

        public bool Stores(int timestamp) =>
            Timestamp <= timestamp && timestamp - Timestamp <= SylvieKit.HeartBloomDurationMs;

        public bool IsAlive(int timestamp) =>
            Timestamp <= timestamp && timestamp - Timestamp <= SylvieKit.HeartBloomDurationMs + (TickIntervalMs / 2);

        public void Feed(int timestamp, long effective, long overheal, double storedShare)
        {
            FedEffective += effective;
            FedOverheal += overheal;

            if (FirstStoredAt is null && Fed * storedShare >= SylvieKit.HeartBloomMinimumRelease)
                FirstStoredAt = timestamp;
        }

        /// <summary>
        /// Ticks before the Heart Bloom or the pull ended with enough stored for a release. The game skips a tick
        /// with less stored.
        /// </summary>
        public int ExpectedReleases(int pullEnd)
        {
            var ticks = Math.Max(0, Math.Min(Timestamp + SylvieKit.HeartBloomDurationMs, pullEnd) - Timestamp) / TickIntervalMs;
            return Enumerable.Range(1, ticks).Count(HasStoredBy);
        }

        private bool HasStoredBy(int tick) =>
            FirstStoredAt is { } storedAt && Timestamp + (tick * TickIntervalMs) >= storedAt;

        /// <summary>
        /// The game's count of the bloom's releases at the release at <paramref name="index"/>: the bloom's ticks to
        /// that release with enough stored. A tick with enough stored counts when it heals no ally, and then has
        /// no heal in the log.
        /// </summary>
        private int ReleaseNumber(int index)
        {
            var ticks = (int)Math.Round((_releases[index].Timestamp - Timestamp) / (double)TickIntervalMs);
            return Math.Max(index + 1, Enumerable.Range(1, Math.Max(0, ticks)).Count(HasStoredBy));
        }

        public void Record(int timestamp, long effective, long overheal, double powerScaler)
        {
            if (!HasReleasedAt(timestamp))
                _releases.Add(new ReleaseCapture { Timestamp = timestamp, Fed = Fed, PowerScaler = powerScaler });

            _releases[^1].Effective += effective;
            _releases[^1].Overheal += overheal;
        }

        public bool HasReleasedAt(int timestamp) =>
            _releases.Count > 0 && timestamp - _releases[^1].Timestamp <= ReleaseSpreadMs;

        /// <summary>
        /// Every release with the healing it does to each ally: the healing stored at the release, times In
        /// Bloom's factor on the bloom's first <paramref name="increasedReleases"/> releases by the game's count,
        /// times the destruction factor, times The Mystic's factor at the release.
        /// </summary>
        public List<HeartBloomRelease> Releases(double storedShare, int increasedReleases) =>
        [
            .. _releases.Select((release, index) =>
            {
                var stored = release.Fed * storedShare;
                var scale = (ReleaseNumber(index) <= increasedReleases ? SylvieKit.InBloomHealScale : 1.0)
                    * DestructionScale(index)
                    * release.PowerScaler;

                return new HeartBloomRelease(
                    release.Timestamp,
                    (long)Math.Round(stored),
                    scale,
                    (long)Math.Round(stored * scale),
                    release.Effective,
                    release.Overheal);
            })
        ];

        /// <summary>
        /// Factor of the release a Heart Bloom does at its destruction: the time since its last release over the
        /// tick interval. The release at <paramref name="index"/> is that release when it is the bloom's last, is
        /// off the bloom's ticks, and is under one tick interval after the release before it. A destruction on the
        /// bloom's last tick reads as a release on that tick, with factor 1.
        /// </summary>
        private double DestructionScale(int index)
        {
            if (index < _releases.Count - 1) return 1.0;

            var release = _releases[index];
            var sinceLastRelease = release.Timestamp - (index > 0 ? _releases[index - 1].Timestamp : Timestamp);
            var sinceTick = (release.Timestamp - Timestamp) % TickIntervalMs;

            return sinceLastRelease < TickIntervalMs - ReleaseSpreadMs && sinceTick > ReleaseSpreadMs
                ? sinceLastRelease / (double)TickIntervalMs
                : 1.0;
        }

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

    private sealed class ReleaseCapture
    {
        public int Timestamp { get; init; }
        public long Fed { get; init; }
        public double PowerScaler { get; init; }
        public long Effective { get; set; }
        public long Overheal { get; set; }
    }
}

public sealed record HeartBloomCast(
    int Timestamp,
    long FlutterflyEffective,
    long FlutterflyOverheal,
    bool BlueyAssigned,
    bool BlueyOnAlly,
    IReadOnlyList<HeartBloomRelease> Releases,
    int ExpectedReleases,
    double StoredShare)
{
    /// <summary>Flutterfly Healing done while this Heart Bloom was alive, overheal included.</summary>
    public long FlutterflyFed => FlutterflyEffective + FlutterflyOverheal;

    /// <summary>Healing stored over this Heart Bloom's life: <see cref="FlutterflyFed"/> times <see cref="StoredShare"/>, rounded to a whole number.</summary>
    public long Stored => (long)Math.Round(FlutterflyFed * StoredShare);

    /// <summary>Healing the releases did to an ally in range of every one, overheal included.</summary>
    public long HealPerAlly => Releases.Sum(release => release.HealPerAlly);

    public long Effective => Releases.Sum(release => release.Effective);

    public long Overheal => Releases.Sum(release => release.Overheal);

    public long TotalHealing => Effective + Overheal;

    public double OverhealShare => TotalHealing > 0 ? Overheal / (double)TotalHealing : 0;

    public bool ReleasedInFull => Releases.Count >= ExpectedReleases;
}

/// <summary>One release of a Heart Bloom.</summary>
/// <param name="Timestamp">Time of the release's first heal.</param>
/// <param name="Stored">Healing stored at the release.</param>
/// <param name="Scale">Factor on <paramref name="Stored"/>: In Bloom's, the destruction release's and The Mystic's, multiplied.</param>
/// <param name="HealPerAlly">Healing the release does to each ally in range, overheal included.</param>
/// <param name="Effective">Effective healing of the release over every ally.</param>
/// <param name="Overheal">Overheal of the release over every ally.</param>
public sealed record HeartBloomRelease(int Timestamp, long Stored, double Scale, long HealPerAlly, long Effective, long Overheal);
