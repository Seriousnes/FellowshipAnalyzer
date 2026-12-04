using FellowshipAnalyzer.Core.Common.Spells;
using FellowshipAnalyzer.Core.Events;

namespace FellowshipAnalyzer.Core.Analysis;

/// <summary>
/// The player's active time in one pull: every span spent casting, channeling or on the Global Cooldown,
/// and the gaps between those spans.
/// <list type="bullet">
///   <item>A completed cast is active from its <see cref="BeginCastEvent"/> to its completion, or to the end
///   of its Global Cooldown, whichever is later.</item>
///   <item>An instant cast with a Global Cooldown is active for that Global Cooldown. An instant cast with no
///   Global Cooldown has no active span.</item>
///   <item>A channel is active from its <see cref="BeginChannelEvent"/> to its <see cref="EndChannelEvent"/>.
///   A channel with no <see cref="EndChannelEvent"/> is active for its ability's channel time, with no Haste,
///   or until the player's next begincast, channel or instant cast with a Global Cooldown, whichever is
///   earlier. A channel's active span lasts at least to the end of its Global Cooldown.</item>
///   <item>A cancelled begincast has no active span.</item>
///   <item>A cast or channel counts only when its ability is in the hero's spellbook or in
///   <see cref="SpellRegistry"/>, so mounting, drinking and using a dungeon object never do.</item>
/// </list>
/// The measured span is the whole pull. An idle span shorter than <see cref="MinimumGapMs"/> counts as
/// active, at the pull's start and end as between casts. Any other idle span is a <see cref="DowntimeGap"/>.
/// <para>
/// Healing time is the union of the spans of casts of an ability that heals or shields. An ability heals or
/// shields when one of the player's heal or absorb events anywhere in the dungeon has the ability's id, or
/// has the ability's name under the id of an effect the ability applies.
/// </para>
/// </summary>
[ForPull(PullKind.Single | PullKind.Multi)]
[Dependency<Abilities>]
[Dependency<AbilityTracker>]
public sealed partial class DowntimeAnalyzer : Analyzer
{
    /// <summary>The shortest idle span that counts as a <see cref="DowntimeGap"/>, in milliseconds.</summary>
    public const int MinimumGapMs = 100;

    private const int ChannelCastPairingMs = 200;

    private readonly List<Entry> _entries = [];
    private readonly HashSet<CastEvent> _completions = [];
    private Summary? _summary;

    /// <summary>The pull's duration in milliseconds, the denominator of every share.</summary>
    public int PullDurationMs => Math.Max(0, Pull.EndTime - Pull.StartTime);

    /// <summary>Milliseconds of the pull spent casting, channeling or on the Global Cooldown.</summary>
    public int ActiveMs => PullDurationMs - DowntimeMs;

    /// <summary>Milliseconds of the pull inside a <see cref="DowntimeGap"/>.</summary>
    public int DowntimeMs => Materialize().Gaps.Sum(gap => gap.DurationMs);

    /// <summary>Share (0-1) of the pull spent casting, channeling or on the Global Cooldown.</summary>
    public double ActiveShare => PullDurationMs > 0 ? (double)ActiveMs / PullDurationMs : 0;

    /// <summary>Milliseconds of the pull spent casting, channeling or on the Global Cooldown of an ability that heals or shields.</summary>
    public int HealingActiveMs => Materialize().HealingSegments.Sum(segment => segment.DurationMs);

    /// <summary>Share (0-1) of the pull spent casting, channeling or on the Global Cooldown of an ability that heals or shields.</summary>
    public double HealingActiveShare => PullDurationMs > 0 ? (double)HealingActiveMs / PullDurationMs : 0;

    /// <summary>The pull's active spans in time order, idle spans under <see cref="MinimumGapMs"/> included.</summary>
    public List<ActiveSegment> ActiveSegments => Materialize().ActiveSegments;

    /// <summary>The union of the spans of casts of an ability that heals or shields, in time order.</summary>
    public List<ActiveSegment> HealingSegments => Materialize().HealingSegments;

    /// <summary>Idle spans of at least <see cref="MinimumGapMs"/>, in time order.</summary>
    public List<DowntimeGap> Gaps => Materialize().Gaps;

    /// <summary>Every cast, instant and channel with an active span, in time order.</summary>
    public List<CastActivity> Activities => Materialize().Activities;

    [On<BeginCastEvent>(By = Actor.Player)]
    private void OnBeginCast(BeginCastEvent beginCast)
    {
        if (!IsGameAbility(beginCast.Ability)) return;

        if (beginCast.CastEvent is { } completion)
            _completions.Add(completion);

        _entries.Add(new BegunCast(beginCast));
    }

    [On<CastEvent>(By = Actor.Player)]
    private void OnCast(CastEvent cast)
    {
        if (_completions.Contains(cast) || !IsGameAbility(cast.Ability)) return;

        _entries.Add(new InstantCast(cast));
    }

    [On<BeginChannelEvent>(By = Actor.Player)]
    private void OnBeginChannel(BeginChannelEvent beginChannel)
    {
        if (!IsGameAbility(beginChannel.Ability)) return;

        _entries.Add(new BegunChannel(beginChannel, Milliseconds(SpellOf(beginChannel.Ability)?.ChannelDuration)));
    }

    private bool IsGameAbility(Ability ability) =>
        Abilities.GetAbility(ability.Id) is not null || SpellRegistry.MaybeGet(ability.Id) is not null;

    private Spell? SpellOf(Ability ability) =>
        Abilities.GetAbility(ability.Id)?.SpellFor(ability.Id) ?? SpellRegistry.MaybeGet(ability.Id);

    private static int Milliseconds(double? seconds) =>
        seconds is > 0 ? (int)Math.Round(seconds.Value * 1000) : 0;

    private static int GlobalCooldownEnd(GlobalCooldownEvent? globalCooldown, int start) =>
        globalCooldown is null ? start : globalCooldown.Timestamp + globalCooldown.Duration;

    private Summary Materialize() => _summary ??= Summarize();

    private Summary Summarize()
    {
        var instants = _entries.OfType<InstantCast>()
            .Where(instant => instant.Event.GlobalCooldown is not null && !OpensChannel(instant))
            .ToList();

        var actionStarts = _entries
            .Where(entry => entry is BegunCast or BegunChannel)
            .Select(entry => entry.Timestamp)
            .Concat(instants.Select(instant => instant.Timestamp))
            .Order()
            .ToList();

        var heals = HealingAbilities();
        bool Heals(Ability ability) => heals.Ids.Contains(ability.Id) || heals.Names.Contains(ability.Name);

        var activities = new List<CastActivity>();

        foreach (var entry in _entries)
        {
            switch (entry)
            {
                case BegunCast { Event: { IsCancelled: false, CastEvent: { } completion } } begun:
                    activities.Add(new CastActivity(
                        begun.Event.Ability,
                        CastActivityKind.Cast,
                        begun.Timestamp,
                        completion.Timestamp,
                        GlobalCooldownEnd(begun.Event.GlobalCooldown, begun.Timestamp),
                        Heals(begun.Event.Ability)));
                    break;

                case BegunChannel channel:
                    activities.Add(new CastActivity(
                        channel.Event.Ability,
                        CastActivityKind.Channel,
                        channel.Timestamp,
                        ChannelEnd(channel, actionStarts),
                        GlobalCooldownEnd(channel.Event.GlobalCooldown, channel.Timestamp),
                        Heals(channel.Event.Ability)));
                    break;
            }
        }

        foreach (var instant in instants)
        {
            activities.Add(new CastActivity(
                instant.Event.Ability,
                CastActivityKind.Instant,
                instant.Timestamp,
                instant.Timestamp,
                GlobalCooldownEnd(instant.Event.GlobalCooldown, instant.Timestamp),
                Heals(instant.Event.Ability)));
        }

        activities = [.. activities.OrderBy(static activity => activity.Start)];

        var merged = Union(activities);
        var (active, gaps) = FoldShortIdle(merged);

        return new Summary(
            activities,
            active,
            gaps,
            Union(activities.Where(activity => activity.Healing)));
    }

    private bool OpensChannel(InstantCast instant) =>
        _entries.Any(entry => entry is BegunChannel channel
            && channel.Event.Ability.FSLID == instant.Event.Ability.FSLID
            && Math.Abs(channel.Timestamp - instant.Timestamp) <= ChannelCastPairingMs);

    private int ChannelEnd(BegunChannel channel, List<int> actionStarts)
    {
        if (channel.Event.EndChannel is { } end)
            return end.Timestamp;

        if (channel.ChannelTimeMs <= 0)
            return channel.Timestamp;

        var scheduledEnd = channel.Timestamp + channel.ChannelTimeMs;
        return NextActionAfter(actionStarts, channel.Timestamp) is { } next ? Math.Min(scheduledEnd, next) : scheduledEnd;
    }

    private static int? NextActionAfter(List<int> actionStarts, int timestamp)
    {
        foreach (var start in actionStarts)
        {
            if (start > timestamp)
                return start;
        }

        return null;
    }

    private (HashSet<int> Ids, HashSet<string> Names) HealingAbilities()
    {
        var restoring = AbilityTracker.BySpell.Where(row => row.Heals > 0 || row.Absorbs > 0).ToList();
        return (
            [.. restoring.Select(row => row.SpellId)],
            [.. restoring.Select(row => row.Name).Where(name => !string.IsNullOrEmpty(name))]);
    }

    private List<ActiveSegment> Union(IEnumerable<CastActivity> activities)
    {
        var merged = new List<ActiveSegment>();
        foreach (var activity in activities)
        {
            var start = Math.Clamp(activity.Start, Pull.StartTime, Pull.EndTime);
            var end = Math.Clamp(activity.End, Pull.StartTime, Pull.EndTime);
            if (end <= start)
                continue;

            if (merged.Count > 0 && start <= merged[^1].End)
            {
                merged[^1] = merged[^1] with { End = Math.Max(merged[^1].End, end) };
                continue;
            }

            merged.Add(new ActiveSegment(start, end));
        }

        return merged;
    }

    private (List<ActiveSegment> Active, List<DowntimeGap> Gaps) FoldShortIdle(List<ActiveSegment> merged)
    {
        var active = new List<ActiveSegment>();
        var gaps = new List<DowntimeGap>();
        var cursor = Pull.StartTime;
        var activeStart = Pull.StartTime;

        foreach (var segment in merged)
        {
            if (segment.Start - cursor >= MinimumGapMs)
            {
                if (cursor > activeStart)
                    active.Add(new ActiveSegment(activeStart, cursor));
                gaps.Add(new DowntimeGap(cursor, segment.Start));
                activeStart = segment.Start;
            }

            cursor = segment.End;
        }

        if (Pull.EndTime - cursor >= MinimumGapMs)
        {
            if (cursor > activeStart)
                active.Add(new ActiveSegment(activeStart, cursor));
            gaps.Add(new DowntimeGap(cursor, Pull.EndTime));
        }
        else if (Pull.EndTime > activeStart)
        {
            active.Add(new ActiveSegment(activeStart, Pull.EndTime));
        }

        return (active, gaps);
    }

    private abstract record Entry(int Timestamp);

    private sealed record BegunCast(BeginCastEvent Event) : Entry(Event.Timestamp);

    private sealed record InstantCast(CastEvent Event) : Entry(Event.Timestamp);

    private sealed record BegunChannel(BeginChannelEvent Event, int ChannelTimeMs) : Entry(Event.Timestamp);

    private sealed record Summary(
        List<CastActivity> Activities,
        List<ActiveSegment> ActiveSegments,
        List<DowntimeGap> Gaps,
        List<ActiveSegment> HealingSegments);
}

/// <summary>The kind of a <see cref="CastActivity"/>.</summary>
public enum CastActivityKind
{
    /// <summary>An instant cast, active for its Global Cooldown.</summary>
    Instant,

    /// <summary>A cast with a cast time, active from its begincast to its completion or the end of its Global Cooldown.</summary>
    Cast,

    /// <summary>A channel, active until the channel ends or its Global Cooldown ends.</summary>
    Channel,
}

/// <summary>One cast, instant or channel with an active span.</summary>
/// <param name="Ability">The ability cast or channeled.</param>
/// <param name="Kind">Instant, cast or channel.</param>
/// <param name="Start">The start of the cast, instant or channel, in absolute log milliseconds.</param>
/// <param name="Finish">The cast's completion or the channel's end. Equal to <paramref name="Start"/> for an instant.</param>
/// <param name="GlobalCooldownEnd">The end of its Global Cooldown. Equal to <paramref name="Start"/> when it has none.</param>
/// <param name="Healing">True when the ability heals or shields.</param>
public sealed record CastActivity(Ability Ability, CastActivityKind Kind, int Start, int Finish, int GlobalCooldownEnd, bool Healing)
{
    /// <summary>The end of the active span, the later of <see cref="Finish"/> and <see cref="GlobalCooldownEnd"/>.</summary>
    public int End => Math.Max(Finish, GlobalCooldownEnd);
}

/// <summary>A span of the pull the player spent casting, channeling or on the Global Cooldown.</summary>
/// <param name="Start">The span's start, in absolute log milliseconds.</param>
/// <param name="End">The span's end, in absolute log milliseconds.</param>
public sealed record ActiveSegment(int Start, int End)
{
    /// <summary>The span's length in milliseconds.</summary>
    public int DurationMs => End - Start;
}

/// <summary>An idle span of at least <see cref="DowntimeAnalyzer.MinimumGapMs"/>.</summary>
/// <param name="Start">The gap's start, in absolute log milliseconds.</param>
/// <param name="End">The gap's end, in absolute log milliseconds.</param>
public sealed record DowntimeGap(int Start, int End)
{
    /// <summary>The gap's length in milliseconds.</summary>
    public int DurationMs => End - Start;
}
