using FellowshipAnalyzer.Core.Events;

namespace FellowshipAnalyzer.Core.Analysis.Normalizers;

/// <summary>
/// Pre-processes cast and channel events before any module sees them:
/// <list type="bullet">
///   <item>Removes FellowshipLogs <c>fake+activation</c> cast events (redundant with the accompanying begincast).</item>
///   <item>Removes an <c>activation</c> cast event that repeats a completed cast at the same timestamp.</item>
///   <item>
///     Links each <see cref="BeginCastEvent"/> to its completing <see cref="CastEvent"/> via
///     <see cref="BeginCastEvent.CastEvent"/>. The completion is the first non-activation cast of the same
///     ability by the same source before that source's next <see cref="BeginCastEvent"/>, or its next
///     <see cref="BeginChannelEvent"/> of another ability. A begincast with no completion is marked
///     <see cref="BeginCastEvent.IsCancelled"/>. Casts of other abilities in between, instants and auto
///     attacks alike, neither complete nor cancel it.
///   </item>
///   <item>Links <see cref="EndChannelEvent"/> back to its <see cref="BeginChannelEvent"/> via <see cref="EndChannelEvent.BeginChannel"/>.</item>
///   <item>
///     When a <see cref="CastEvent"/> is immediately followed by a <see cref="BeginChannelEvent"/> for the same
///     source and spell GUID (within <see cref="MaxChannelCastWindowMs"/>), establishes the expected
///     cast-to-channel relationship contract:
///     <list type="bullet">
///       <item><see cref="BaseCastEvent.Channel"/> on the <see cref="CastEvent"/> → <see cref="EndChannelEvent"/></item>
///       <item><see cref="BeginCastEvent.Channel"/> → <see cref="BeginChannelEvent"/> (when a begincast preceded the cast)</item>
///       <item><see cref="EndChannelEvent.BeginChannel"/> → <see cref="BeginChannelEvent"/> (already linked)</item>
///     </list>
///   </item>
/// </list>
/// </summary>
public sealed class CastLinkNormalizer : IEventNormalizer
{
    private const int MaxChannelCastWindowMs = 200;

    /// <inheritdoc/>
    public int Priority => 0;

    /// <inheritdoc/>
    public List<Event> Normalize(List<Event> events, int playerId)
    {
        var pendingCasts = new Dictionary<int, BeginCastEvent>();
        var pendingChannels = new Dictionary<(int abilityId, int sourceId), BeginChannelEvent>();

        var pendingChannelCasts = new Dictionary<(int abilityId, int sourceId), (CastEvent Cast, BeginCastEvent? BeginCast, int Timestamp)>();
        var pendingCastForEndChannel = new Dictionary<(int abilityId, int sourceId), CastEvent>();

        var duplicateActivations = new HashSet<(int timestamp, int abilityGuid, int sourceId)>();
        foreach (var e in events)
        {
            if (e is CastEvent { Activation: false, Fake: false } cast && cast.Ability is not null)
                duplicateActivations.Add((cast.Timestamp, cast.Ability.FSLID, cast.SourceId));
        }

        var fixedEvents = new List<Event>();

        foreach (var e in events)
        {
            if (e is CastEvent { Activation: true } activationCast)
            {
                if (activationCast.Fake)
                    continue;

                if (activationCast.Ability is not null &&
                    duplicateActivations.Contains((activationCast.Timestamp, activationCast.Ability.FSLID, activationCast.SourceId)))
                    continue;
            }

            fixedEvents.Add(e);

            switch (e)
            {
                case BeginCastEvent bc when bc.Ability is not null:
                    Cancel(pendingCasts, bc.SourceId);
                    pendingCasts[bc.SourceId] = bc;
                    break;

                case CastEvent cast when cast.Ability is not null:
                    {
                        var castKey = (cast.Ability.FSLID, cast.SourceId);

                        BeginCastEvent? linkedBeginCast = null;
                        if (!cast.Activation
                            && pendingCasts.TryGetValue(cast.SourceId, out var beginCast)
                            && beginCast.Ability.FSLID == cast.Ability.FSLID)
                        {
                            beginCast.CastEvent = cast;
                            linkedBeginCast = beginCast;
                            pendingCasts.Remove(cast.SourceId);
                        }

                        pendingChannelCasts[castKey] = (cast, linkedBeginCast, cast.Timestamp);
                        break;
                    }

                case BeginChannelEvent beginChannel when beginChannel.Ability is not null:
                    {
                        if (pendingCasts.TryGetValue(beginChannel.SourceId, out var pendingCast)
                            && pendingCast.Ability.FSLID != beginChannel.Ability.FSLID)
                            Cancel(pendingCasts, beginChannel.SourceId);

                        var channelKey = (beginChannel.Ability.FSLID, beginChannel.SourceId);
                        pendingChannels[channelKey] = beginChannel;

                        if (pendingChannelCasts.TryGetValue(channelKey, out var castInfo)
                            && beginChannel.Timestamp - castInfo.Timestamp <= MaxChannelCastWindowMs)
                        {
                            castInfo.BeginCast?.Channel = beginChannel;
                            pendingCastForEndChannel[channelKey] = castInfo.Cast;
                            pendingChannelCasts.Remove(channelKey);
                        }
                        break;
                    }

                case EndChannelEvent ec when ec.Ability is not null:
                    var ecKey = (ec.Ability.FSLID, ec.SourceId);
                    if (pendingChannels.TryGetValue(ecKey, out var beginChannel2))
                    {
                        ec.BeginChannel = beginChannel2;
                        beginChannel2.EndChannel = ec;
                        pendingChannels.Remove(ecKey);
                    }

                    if (pendingCastForEndChannel.TryGetValue(ecKey, out var channelCast))
                    {
                        channelCast.Channel = ec;
                        pendingCastForEndChannel.Remove(ecKey);
                    }
                    break;
            }
        }

        foreach (var sourceId in pendingCasts.Keys.ToList())
            Cancel(pendingCasts, sourceId);

        return fixedEvents;
    }

    private static void Cancel(Dictionary<int, BeginCastEvent> pendingCasts, int sourceId)
    {
        if (!pendingCasts.Remove(sourceId, out var pending))
            return;

        pending.IsCancelled = true;
        pending.CastEvent = null;
    }
}
