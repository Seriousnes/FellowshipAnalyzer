using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Core.Game;

namespace FellowshipAnalyzer.Core.Analysis.Normalizers;

/// <summary>
/// Fabricates a <see cref="ResourceChangeEvent"/> for every change in a unit's resources, read from the
/// <see cref="Event.SourceResources"/> and <see cref="Event.TargetResources"/> blocks on events, so a
/// module follows a resource by subscribing to its changes rather than inspecting every event.
/// <para>
/// Each unit's resources are compared with the last block that named the same unit. A resource whose
/// amount or maximum differs, or that the unit's first block reports, becomes one change event naming
/// the event whose block revealed it as its <see cref="Event.Trigger"/>. Hit points are not a resource
/// and raise no change.
/// </para>
/// <para>
/// A change follows the last event of its timestamp, because a block on an event at a hit's timestamp,
/// such as an enemy's cast, has the resources after the hit. A cast's own source block is read before the
/// cast spends, so every change of the casting unit read up to that block precedes the cast. Each unit's
/// changes and casts therefore keep the order their blocks were read in. A change never crosses a
/// <see cref="PullStartEvent"/>, <see cref="PullEndEvent"/> or <see cref="DungeonEndEvent"/>.
/// </para>
/// <para>
/// Runs at <see cref="Priority"/> 50, after <see cref="ResourceNormalizer"/> (-50) has rescaled the
/// blocks and <see cref="CastLinkNormalizer"/> (0) has dropped duplicate casts, and before
/// <see cref="EventLinkNormalizer"/> (100), so a link rule can name a change event.
/// </para>
/// </summary>
public sealed class ResourceChangeNormalizer : IEventNormalizer
{
    /// <inheritdoc/>
    public int Priority => 50;

    /// <inheritdoc/>
    public List<Event> Normalize(List<Event> events, int playerId)
    {
        var lastSeen = new Dictionary<(int UnitId, int Instance, ResourceTypes Type), ClassResource>();
        var pending = new List<PendingChange>();
        var normalized = new List<Event>(events.Count);

        foreach (var e in events)
        {
            if (pending.Count > 0 && (IsBoundary(e) || e.Timestamp != pending[0].Change.Timestamp))
                AddAll(normalized, pending);

            if (e is BaseCastEvent cast)
            {
                var instance = SourceInstance(e);
                ReadChanges(pending, lastSeen, e, cast.SourceId, instance, e.SourceResources);
                AddUnit(normalized, pending, cast.SourceId, instance);
                normalized.Add(e);
                ReadChanges(pending, lastSeen, e, cast.TargetId, TargetInstance(e), e.TargetResources);
                continue;
            }

            normalized.Add(e);

            if (e is IHasSourceEvent source)
                ReadChanges(pending, lastSeen, e, source.SourceId, SourceInstance(e), e.SourceResources);

            if (e is IHasTargetEvent target)
                ReadChanges(pending, lastSeen, e, target.TargetId, TargetInstance(e), e.TargetResources);
        }

        AddAll(normalized, pending);

        return normalized;
    }

    private static bool IsBoundary(Event e) => e is PullStartEvent or PullEndEvent or DungeonEndEvent;

    private static void AddAll(List<Event> normalized, List<PendingChange> pending)
    {
        foreach (var entry in pending)
            normalized.Add(entry.Change);

        pending.Clear();
    }

    private static void AddUnit(List<Event> normalized, List<PendingChange> pending, int unitId, int instance)
    {
        foreach (var entry in pending)
            if (entry.UnitId == unitId && entry.Instance == instance)
                normalized.Add(entry.Change);

        pending.RemoveAll(entry => entry.UnitId == unitId && entry.Instance == instance);
    }

    private static void ReadChanges(
        List<PendingChange> pending,
        Dictionary<(int UnitId, int Instance, ResourceTypes Type), ClassResource> lastSeen,
        Event revealing,
        int unitId,
        int instance,
        ActorResources? resources)
    {
        if (resources is null) return;

        foreach (var resource in resources.Resources)
        {
            var key = (unitId, instance, resource.Type);
            var hasPrevious = lastSeen.TryGetValue(key, out var previous);
            if (hasPrevious && previous!.Amount == resource.Amount && previous.Max == resource.Max) continue;

            lastSeen[key] = resource;
            pending.Add(new PendingChange(
                unitId,
                instance,
                CreateChange(revealing, unitId, resource, hasPrevious ? previous!.Amount : null, resources)));
        }
    }

    private static ResourceChangeEvent CreateChange(
        Event revealing,
        int unitId,
        ClassResource resource,
        int? previousAmount,
        ActorResources resources)
    {
        var ability = revealing is not BaseCastEvent && revealing is IAbilityEvent { Ability: { } known }
            ? known
            : Ability.UnknownAbility;

        return new ResourceChangeEvent
        {
            Timestamp = revealing.Timestamp,
            DungeonId = revealing.DungeonId,
            Prepull = revealing.Prepull,
            Fabricated = true,
            Trigger = revealing,
            Ability = ability,
            AbilityGameId = ability.FSLID,
            SourceId = unitId,
            TargetId = revealing is IHasTargetEvent target ? target.TargetId : unitId,
            ResourceChangeType = resource.Type,
            ResourceChange = resource.Amount - (previousAmount ?? 0),
            ResourceAmount = resource.Amount,
            PreviousResourceAmount = previousAmount,
            ResourceMax = resource.Max,
            UnitResources = resources,
        };
    }

    private static int SourceInstance(Event e) =>
        e is IHasSourceWithInstanceEvent { SourceInstance: { } instance } ? instance : 0;

    private static int TargetInstance(Event e) =>
        e is IHasTargetWithInstanceEvent { TargetInstance: { } instance } ? instance : 0;

    private readonly record struct PendingChange(int UnitId, int Instance, ResourceChangeEvent Change);
}
