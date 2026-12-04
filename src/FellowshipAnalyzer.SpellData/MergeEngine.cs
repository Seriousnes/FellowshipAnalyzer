using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Common.Spells;
using FellowshipAnalyzer.Core.Game;
using FellowshipAnalyzer.Core.UI;
using FellowshipAnalyzer.SpellData.Json;
using FellowshipAnalyzer.SpellData.Model;
using FellowshipAnalyzer.SpellData.Sources;

namespace FellowshipAnalyzer.SpellData;

/// <summary>
/// All upstream data sources loaded and ready for <see cref="MergeEngine.Run"/>.
/// Declared as a record so callers can produce patched variants via <c>with { … }</c>.
/// </summary>
public record MergeInputs(
    ExportSource Export,
    IconSource Icons,
    OverridesSource Overrides,
    GenerationSource Generation)
{
    /// <summary>Loads every upstream source from the committed file paths.</summary>
    public static MergeInputs Load() => new(
        ExportSource.Load(SourcePaths.Entities, SourcePaths.Settings),
        IconSource.Load(SourcePaths.Entities),
        OverridesSource.Load(SourcePaths.Overrides),
        GenerationSource.Load(SourcePaths.Entities));
}

/// <summary>
/// Composes the loaded sources into a list of curated Core <see cref="Spell"/> instances for every hero.
/// </summary>
public static class MergeEngine
{
    /// <summary>
    /// Selects every export ability into the scope that owns it: a <see cref="AbilityCategory.Relic"/> or
    /// <see cref="AbilityCategory.Weapon"/> ability is granted by equipment, so it is routed once to <c>items</c>;
    /// every other ability is routed to each hero scope its <c>heroes</c> array names. Each effect the export marks
    /// as <c>partOf</c> an ability follows that ability into the same scope, and both are enriched with an icon
    /// from the export. After auto-selection, applies overrides.
    /// </summary>
    public static MergeResult Run(MergeInputs inputs)
    {
        var spells = new List<CuratedSpell>();
        var gaps = new List<Gap>();

        var effectsByAbility = inputs.Export.Effects.Values
            .Where(e => e.PartOf is { Type: "ability" })
            .GroupBy(e => e.PartOf!.Id)
            .ToDictionary(g => g.Key, g => g.OrderBy(e => e.Id).ToList());

        foreach (var (scope, abilities) in RouteAbilities(inputs.Export, gaps))
        {
            foreach (var ability in abilities)
            {
                if (string.IsNullOrEmpty(ability.Name))
                {
                    gaps.Add(new Gap(scope, $"ability {ability.Id}", GapKind.MissingName));
                    continue;
                }

                var member = MemberNaming.Sanitize(ability.Name);
                var icon = inputs.Icons.IconFor(SpellKind.Ability, ability.Id) ?? string.Empty;
                var costs = Costs.Map(ability, gaps, scope, member);
                var abilityCategory = inputs.Export.CategoryFor(ability.Category);
                var generation = GenerationFor(
                    inputs, FSLID.FromNative(SpellKind.Ability, ability.Id), gaps, scope, member);
                var interruptsSpell = InterruptsSpell(
                    ability, effectsByAbility.GetValueOrDefault(ability.Id) ?? []);

                var prov = new ProvenanceBuilder()
                    .Set("id", ProvenanceSource.Export)
                    .Set("kind", ProvenanceSource.Export)
                    .Set("name", ProvenanceSource.Export)
                    .SetIf("icon", icon.Length > 0, ProvenanceSource.Export)
                    .SetIf("abilityCategory", abilityCategory.HasValue, ProvenanceSource.Export)
                    .SetIf("cooldown", ability.Cooldown.HasValue, ProvenanceSource.Export)
                    .SetIf("cooldownScaling", ability.CooldownScaling is not null, ProvenanceSource.Export)
                    .SetIf("globalCooldown", ability.GlobalCooldown.HasValue, ProvenanceSource.Export)
                    .SetIf("globalCooldownScalesWithHaste", ability.GlobalCooldownScalesWithHaste.HasValue, ProvenanceSource.Export)
                    .SetIf("chargeGrant", ability.HasteGrantedBy.Count > 0, ProvenanceSource.Export)
                    .SetIf("castTimeScalesWithHaste", ability.CastTimeScalesWithHaste, ProvenanceSource.Export)
                    .SetIf("interruptsSpell", interruptsSpell, ProvenanceSource.Export)
                    .SetIf("range", ability.Range.HasValue, ProvenanceSource.Export)
                    .SetIf("radius", ability.Radius.HasValue, ProvenanceSource.Export)
                    .Set("charges", ProvenanceSource.Export)
                    .SetIf("castDuration", ability.CastTime.HasValue, ProvenanceSource.Export)
                    .SetIf("channelDuration", ability.ChannelTime.HasValue, ProvenanceSource.Export)
                    .SetIf("channelTickInterval", ability.ChannelTick.HasValue, ProvenanceSource.Export)
                    .SetIf("costs", costs.Count > 0, ProvenanceSource.Export)
                    .SetIf("resourceGeneration", generation is not null, ProvenanceSource.Export)
                    .Build();

                var spell = BuildSpell(SpellKind.Ability, ability.Id, ability.Name, icon,
                    cooldown: ability.Cooldown,
                    range: ability.Range,
                    radius: ability.Radius,
                    charges: ability.ChargeCount,
                    castDuration: ability.CastTime,
                    channelDuration: ability.ChannelTime,
                    channelTickInterval: ability.ChannelTick,
                    costs: costs,
                    abilityCategory: abilityCategory,
                    resourceGeneration: generation,
                    cooldownScaling: ability.CooldownScaling,
                    globalCooldown: ability.GlobalCooldown,
                    globalCooldownScalesWithHaste: ability.GlobalCooldownScalesWithHaste,
                    chargeGrant: ChargeGrantFor(inputs, ability, scope, member, gaps),
                    castTimeScalesWithHaste: ability.CastTimeScalesWithHaste ? true : null,
                    interruptsSpell: interruptsSpell ? true : null);
                spells.Add(new CuratedSpell(scope, member, spell, prov));

                if (!MemberNaming.IsValidIdentifier(member))
                    gaps.Add(new Gap(scope, member, GapKind.MissingName));
                if (string.IsNullOrEmpty(icon))
                    gaps.Add(new Gap(scope, member, GapKind.MissingIcon));

                if (!effectsByAbility.TryGetValue(ability.Id, out var effects))
                    continue;

                foreach (var effect in effects)
                {
                    if (string.IsNullOrEmpty(effect.Role))
                    {
                        gaps.Add(new Gap(scope, $"{member} (effect {effect.Id})", GapKind.UnresolvedEffect));
                        continue;
                    }

                    var effectMember = MemberNaming.EffectMember(member, effect.Role);
                    var effectGuid = FSLID.FromNative(SpellKind.Effect, effect.Id);
                    var effectIcon = inputs.Icons.IconFor(SpellKind.Effect, effect.Id) ?? string.Empty;
                    var effectGeneration = GenerationFor(inputs, effectGuid, gaps, scope, effectMember);

                    var effectProv = new ProvenanceBuilder()
                        .Set("id", ProvenanceSource.Export)
                        .Set("kind", ProvenanceSource.Export)
                        .SetIf("name", effect.Name is not null, ProvenanceSource.Export)
                        .SetIf("icon", effectIcon.Length > 0, ProvenanceSource.Export)
                        .Set("charges", ProvenanceSource.Export)
                        .SetIf("resourceGeneration", effectGeneration is not null, ProvenanceSource.Export)
                        .Build();

                    var effectSpell = BuildSpell(SpellKind.Effect, effect.Id, effect.Name ?? string.Empty, effectIcon,
                        cooldown: null,
                        range: null,
                        radius: null,
                        charges: 1,
                        castDuration: null,
                        channelDuration: null,
                        channelTickInterval: null,
                        costs: EmptyCosts,
                        resourceGeneration: effectGeneration);
                    spells.Add(new CuratedSpell(scope, effectMember, effectSpell, effectProv));

                    if (!MemberNaming.IsValidIdentifier(effectMember))
                        gaps.Add(new Gap(scope, effectMember, GapKind.MissingName));
                }
            }
        }


        foreach (var (scope, members) in inputs.Overrides.ByScopeAndMember)
        {
            foreach (var (member, delta) in members)
            {
                var overrideId = DeltaId(delta);
                if (overrideId is int oid)
                {
                    var ovKind = DeltaKind(delta) ?? new FSLID(oid).Kind;
                    var targetGuid = FSLID.FromNative(ovKind, new FSLID(oid).NativeId);
                    spells.RemoveAll(s => s.Scope == scope && s.Member != member && s.FSLID.Value == targetGuid.Value);
                }

                var idx = spells.FindIndex(s => s.Scope == scope && s.Member == member);
                if (idx >= 0)
                {
                    spells[idx] = ApplyPatch(spells[idx], delta);
                }
                else if (overrideId is null)
                {
                    gaps.Add(new Gap(scope, member, GapKind.MissingId));
                }
                else
                {
                    var (added, addedGaps) = EnrichById(scope, member, delta, inputs);
                    spells.Add(added);
                    gaps.AddRange(addedGaps);
                }
            }
        }

        foreach (var (scope, members) in inputs.Overrides.ByScopeAndMember)
        {
            foreach (var (member, delta) in members)
            {
                if (!ClaimsSoleHero(delta) || ResolveClaim(spells, scope, member, delta) is not FSLID claimed)
                    continue;

                foreach (var guid in ClaimedWithLinkedEffects(claimed, effectsByAbility))
                    spells.RemoveAll(s => s.Scope != scope && s.FSLID.Value == guid.Value);
            }
        }

        var talents = BuildTalents(inputs, gaps);
        var legendaries = BuildLegendaries(inputs, gaps);

        return new MergeResult(spells, gaps)
        {
            Schools = BuildSchools(inputs, spells),
            Rarities = inputs.Export.Rarities.ToDictionary(r => r.Tier, r => r.Name),
            TexturesSharedAcrossRungs = inputs.Icons.TexturesSharedAcrossRungs,
            Dungeons = inputs.Export.Dungeons.ToDictionary(d => d.Id, d => d.Icon),
            Augmentations = inputs.Export.Augmentations,
            EffectData = inputs.Export.EffectData,
            RatingCurves = inputs.Export.RatingCurves,
            Talents = talents,
            Legendaries = legendaries,
            Tuning = BuildTuning(inputs, spells, talents, legendaries, gaps),
        };
    }

    private const string SpellsContainer = "spells";

    private const string TalentsContainer = "talents";

    private const string LegendariesContainer = "legendaries";

    private const string GlyphsContainer = "glyphs";

    private const string GlyphsScope = "glyphs";

    private const string SharedScope = "shared";

    private static readonly string[] ContainerOrder = [SpellsContainer, TalentsContainer, LegendariesContainer, GlyphsContainer];

    /// <summary>
    /// Selects the numeric tuning rows of every spell, talent, legendary and glyph the merge selected. A member's
    /// rows that share a generated identifier, or whose identifier equals the member name, are left out and the
    /// member is reported as a <see cref="GapKind.TuningNameCollision"/>.
    /// </summary>
    private static List<TuningRow> BuildTuning(
        MergeInputs inputs,
        List<CuratedSpell> spells,
        List<CuratedSpell> talents,
        List<CuratedLegendary> legendaries,
        List<Gap> gaps)
    {
        var tuning = inputs.Export.Tuning;
        var selected = new List<(string Scope, string Container, string Member, SortedDictionary<string, ExportTuningValue> Rows)>();

        foreach (var curated in spells.Where(curated => MemberNaming.IsValidIdentifier(curated.Member)))
        {
            var type = curated.Kind switch
            {
                SpellKind.Ability => "ability",
                SpellKind.Effect => "effect",
                _ => null,
            };

            if (type is not null && tuning.TryGetValue((type, curated.Spell.FSLID.NativeId), out var rows))
                selected.Add((curated.Scope, SpellsContainer, curated.Member, rows));
        }

        foreach (var curated in talents.Where(curated => MemberNaming.IsValidIdentifier(curated.Member)))
        {
            if (tuning.TryGetValue((TalentType, curated.Spell.Id), out var rows))
                selected.Add((curated.Scope, TalentsContainer, curated.Member, rows));
        }

        foreach (var legendary in legendaries.Where(legendary => MemberNaming.IsValidIdentifier(legendary.Member)))
        {
            if (tuning.TryGetValue((LegendaryPowerType, legendary.PowerId), out var rows))
                selected.Add((legendary.Scope, LegendariesContainer, legendary.Member, rows));
        }

        foreach (var glyph in inputs.Export.Glyphs)
        {
            var member = MemberNaming.Sanitize(glyph.Name);
            if (MemberNaming.IsValidIdentifier(member) && tuning.TryGetValue((GlyphType, glyph.Id), out var rows))
                selected.Add((GlyphsScope, GlyphsContainer, member, rows));
        }

        var members = new Dictionary<(string Scope, string Container, string Member), SortedDictionary<string, ExportTuningValue>>();
        foreach (var (scope, container, member, rows) in selected)
            members[(scope, container, member)] = rows;

        var result = new List<TuningRow>();
        foreach (var ((scope, container, member), rows) in members
            .OrderBy(entry => ScopeRank(entry.Key.Scope))
            .ThenBy(entry => entry.Key.Scope, StringComparer.Ordinal)
            .ThenBy(entry => Array.IndexOf(ContainerOrder, entry.Key.Container))
            .ThenBy(entry => entry.Key.Member, StringComparer.Ordinal))
        {
            var identifiers = rows.Keys
                .GroupBy(MemberNaming.TuningIdentifier, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

            var collides = false;
            foreach (var (key, value) in rows)
            {
                var identifier = MemberNaming.TuningIdentifier(key);
                if (identifier.Length == 0 || identifiers[identifier] > 1 || identifier == member)
                {
                    collides = true;
                    continue;
                }

                result.Add(new TuningRow(scope, container, member, key, value));
            }

            if (collides)
                gaps.Add(new Gap(scope, member, GapKind.TuningNameCollision));
        }

        return result;
    }

    private static int ScopeRank(string scope) => scope switch
    {
        SharedScope => 1,
        ItemsScope => 2,
        GlyphsScope => 3,
        _ => 0,
    };


    /// <summary>
    /// The generation the export states for <paramref name="id"/>, reporting each description that states an
    /// amount in a form no rule claims so a missed sentence surfaces instead of being silently dropped.
    /// </summary>
    private static readonly Regex Markup = new("<[^>]*>", RegexOptions.Compiled);

    private static readonly Regex StatedCharges = new(@"(\d+)\s+charges", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// The charge grant the export names for <paramref name="ability"/>: the talent or the hero's legendary
    /// item that holds it, the charge count its description states, and the Cooldown Recovery and Haste the
    /// charge effect takes into its time rate. A grant whose holder or count does not resolve is reported as a gap.
    /// </summary>
    private static ChargeGrant? ChargeGrantFor(
        MergeInputs inputs, ExportAbility? ability, string scope, string member, ICollection<Gap> gaps)
    {
        if (ability is not { HasteGrantedBy: [var granter, ..] })
            return null;

        if (ability.HasteGrantedBy.Count > 1)
            throw new InvalidOperationException(
                $"The export names {ability.HasteGrantedBy.Count} charge grants for ability {ability.Id}; a spell holds one.");

        (GrantSource Source, int Id)? holder = granter.Type switch
        {
            TalentType => (GrantSource.Talent, LoggedTalentId(inputs, scope, granter.Id)),
            LegendaryPowerType => inputs.Export.Legendaries
                .FirstOrDefault(legendary => legendary.PowerId == granter.Id
                    && string.Equals(legendary.Hero, scope, StringComparison.OrdinalIgnoreCase)) is { } legendary
                ? (GrantSource.LegendaryItem, legendary.ItemId)
                : null,
            _ => null,
        };

        var charges = inputs.Export.GrantDescriptions.TryGetValue((granter.Type, granter.Id), out var text)
            && StatedCharges.Match(Markup.Replace(text, string.Empty)) is { Success: true } match
                ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
                : (int?)null;

        if (holder is not { } resolved || charges is not { } count)
        {
            gaps.Add(new Gap(scope, member, GapKind.UnresolvedChargeGrant));
            return null;
        }

        return new ChargeGrant
        {
            Source = resolved.Source,
            Id = resolved.Id,
            Charges = count,
            CooldownScaling = new() { TimeRateCooldownRecovery = true, TimeRateHaste = true },
        };
    }

    /// <summary>
    /// The native id the combat log writes for the export talent <paramref name="talentId"/> of
    /// <paramref name="scope"/>: its <c>uniqueTalentId</c> from the talents overrides, else the export id.
    /// </summary>
    private static int LoggedTalentId(MergeInputs inputs, string scope, int talentId) =>
        inputs.Export.Talents.FirstOrDefault(talent => talent.Id == talentId
                && string.Equals(talent.Hero, scope, StringComparison.OrdinalIgnoreCase)) is { Name: { Length: > 0 } name }
            && inputs.Overrides.TalentsByScopeAndMember.GetValueOrDefault(scope)?.GetValueOrDefault(MemberNaming.TalentMember(name)) is { } delta
            && delta.TryGetPropertyValue(UniqueTalentIdKey, out var value) && value is JsonValue jv && jv.TryGetValue<int>(out var unique)
                ? unique
                : talentId;

    private const string UniqueTalentIdKey = "uniqueTalentId";

    private const string TalentType = "talent";

    private const string LegendaryPowerType = "legendary-power";

    private const string GlyphType = "glyph";

    private static ResourceGeneration? GenerationFor(
        MergeInputs inputs, FSLID id, ICollection<Gap> gaps, string scope, string member)
    {
        var statement = inputs.Generation.For(id);
        if (statement.Unclaimed.Count > 0)
            gaps.Add(new Gap(scope, member, GapKind.UnclaimedGeneration));
        return statement.Stated;
    }

    private static List<(string Scope, List<ExportAbility> Abilities)> RouteAbilities(ExportSource export, List<Gap> gaps)
    {
        var routed = new List<(string Scope, List<ExportAbility> Abilities)>();
        var gearGranted = new List<ExportAbility>();
        var gearSeen = new HashSet<int>();

        foreach (var hero in export.Heroes)
        {
            var scope = hero.Name.ToLowerInvariant();
            if (!HeroNames.Contains(scope))
                gaps.Add(new Gap(scope, scope, GapKind.UnknownScope));

            var kit = new List<ExportAbility>();
            foreach (var ability in export.Abilities.Values
                .Where(a => a.Heroes.Contains(hero.Name, StringComparer.Ordinal))
                .OrderBy(a => a.Id))
            {
                if (export.CategoryFor(ability.Category) is AbilityCategory.Relic or AbilityCategory.Weapon)
                {
                    if (gearSeen.Add(ability.Id))
                        gearGranted.Add(ability);
                }
                else
                {
                    kit.Add(ability);
                }
            }

            routed.Add((scope, kit));
        }

        routed.Add((ItemsScope, [.. gearGranted.OrderBy(a => a.Id)]));
        return routed;
    }

    /// <summary>
    /// Collects every classified damage school in the export into one FSLID-keyed map, then lets any
    /// curated spell with a <see cref="Spell.School"/> override what the export gave that id.
    /// </summary>
    private static Dictionary<int, MagicSchool> BuildSchools(MergeInputs inputs, List<CuratedSpell> spells)
    {
        var schools = new Dictionary<int, MagicSchool>();

        foreach (var ability in inputs.Export.Abilities.Values)
        {
            var school = Schools.FromExport(ability.Schools);
            if (school != default)
                schools[FSLID.FromNative(SpellKind.Ability, ability.Id).Value] = school;
        }

        foreach (var effect in inputs.Export.Effects.Values)
        {
            var school = Schools.FromExport(effect.Schools);
            if (school != default)
                schools[FSLID.FromNative(SpellKind.Effect, effect.Id).Value] = school;
        }

        foreach (var curated in spells)
            if (curated.Spell.School is { } school && school != default)
                schools[curated.FSLID.Value] = school;

        return schools;
    }

    private const string ItemsScope = "items";


    private const string SoleHeroKey = "soleHero";

    private static readonly HashSet<string> CurationKeys = new(StringComparer.Ordinal) { SoleHeroKey };

    /// <summary>
    /// Selects every talent the export slots to a hero into that hero's scope, naming the member from the
    /// talent's own name and taking its icon from the export.
    /// </summary>
    private static List<CuratedSpell> BuildTalents(MergeInputs inputs, List<Gap> gaps)
    {
        var talents = new List<CuratedSpell>();

        foreach (var hero in inputs.Export.Talents.GroupBy(talent => talent.Hero.ToLowerInvariant()))
        {
            var scope = hero.Key;
            if (!HeroNames.Contains(scope))
                gaps.Add(new Gap(scope, scope, GapKind.UnknownScope));

            foreach (var talent in hero)
            {
                if (string.IsNullOrEmpty(talent.Name))
                {
                    gaps.Add(new Gap(scope, $"talent {talent.Id}", GapKind.MissingName));
                    continue;
                }

                var member = MemberNaming.TalentMember(talent.Name);
                var guid = FSLID.FromNative(SpellKind.Talent, talent.Id);
                var icon = inputs.Icons.IconFor(SpellKind.Talent, talent.Id) ?? string.Empty;
                var generation = GenerationFor(inputs, guid, gaps, scope, member);

                var prov = new ProvenanceBuilder()
                    .Set("id", ProvenanceSource.Export)
                    .Set("kind", ProvenanceSource.Export)
                    .Set("name", ProvenanceSource.Export)
                    .SetIf("icon", icon.Length > 0, ProvenanceSource.Export)
                    .SetIf("resourceGeneration", generation is not null, ProvenanceSource.Export)
                    .Build();

                var spell = Spell.FromFSLID(guid, talent.Name, icon) with { ResourceGeneration = generation };
                var curated = new CuratedSpell(scope, member, spell, prov);
                if (inputs.Overrides.TalentsByScopeAndMember.GetValueOrDefault(scope)?.GetValueOrDefault(member) is { } delta)
                    curated = ApplyPatch(curated, delta);
                talents.Add(curated);

                if (!MemberNaming.IsValidIdentifier(member))
                    gaps.Add(new Gap(scope, member, GapKind.MissingName));
                if (icon.Length == 0)
                    gaps.Add(new Gap(scope, member, GapKind.MissingIcon));
            }
        }

        foreach (var (scope, members) in inputs.Overrides.TalentsByScopeAndMember)
            foreach (var member in members.Keys)
                if (!talents.Exists(talent => talent.Scope == scope && talent.Member == member))
                    gaps.Add(new Gap(scope, member, GapKind.UnslottedTalentOverride));

        return talents;
    }

    /// <summary>
    /// Selects every legendary item the export grants a power to into the scope of the hero that equips
    /// it, naming the member from the power. Two items of one hero granting the same power share a
    /// member; the one with the lower item id is kept and the other is reported as a gap.
    /// </summary>
    private static List<CuratedLegendary> BuildLegendaries(MergeInputs inputs, List<Gap> gaps)
    {
        var legendaries = new List<CuratedLegendary>();
        var members = new HashSet<(string Scope, string Member)>();

        foreach (var legendary in inputs.Export.Legendaries)
        {
            var scope = legendary.Hero.ToLowerInvariant();
            if (!HeroNames.Contains(scope))
                gaps.Add(new Gap(scope, scope, GapKind.UnknownScope));

            if (legendary.PowerName.Length == 0)
            {
                gaps.Add(new Gap(scope, $"item {legendary.ItemId}", GapKind.MissingName));
                continue;
            }

            var member = MemberNaming.TalentMember(legendary.PowerName);
            if (!members.Add((scope, member)))
            {
                gaps.Add(new Gap(scope, $"item {legendary.ItemId}", GapKind.MissingName));
                continue;
            }

            legendaries.Add(new CuratedLegendary(
                scope,
                member,
                legendary.ItemId,
                legendary.ItemName,
                legendary.PowerId,
                legendary.PowerName,
                legendary.Slot,
                legendary.Icon));

            if (!MemberNaming.IsValidIdentifier(member))
                gaps.Add(new Gap(scope, member, GapKind.MissingName));
        }

        return
        [
            .. legendaries
                .OrderBy(l => l.Scope, StringComparer.Ordinal)
                .ThenBy(l => l.Member, StringComparer.Ordinal),
        ];
    }

    private static readonly HashSet<string> HeroNames =
        new(Enum.GetNames<HeroName>(), StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<ResourceTypes, int> EmptyCosts =
        [];

    private const string InterruptAbilityTag = "AbilityType.Interrupt";

    private const string InterruptEffectRole = "Interrupt";

    private static bool InterruptsSpell(ExportAbility ability, IEnumerable<ExportEffect> effects) =>
        ability.AbilityTags.Contains(InterruptAbilityTag)
        && effects.Any(effect => effect.Role == InterruptEffectRole);

    private static Spell BuildSpell(
        SpellKind kind, int nativeId, string name, string icon,
        double? cooldown, int? range, int? radius, int charges,
        double? castDuration, double? channelDuration, double? channelTickInterval,
        Dictionary<ResourceTypes, int> costs,
        AbilityCategory? abilityCategory = null,
        ResourceGeneration? resourceGeneration = null,
        CooldownScaling? cooldownScaling = null,
        double? globalCooldown = null,
        bool? globalCooldownScalesWithHaste = null,
        ChargeGrant? chargeGrant = null,
        bool? castTimeScalesWithHaste = null,
        bool? interruptsSpell = null) =>
        Spell.FromFSLID(FSLID.FromNative(kind, nativeId), name, icon) with
        {
            AbilityCategory = abilityCategory,
            ResourceGeneration = resourceGeneration,
            Cooldown = cooldown,
            CooldownScaling = cooldownScaling,
            GlobalCooldown = globalCooldown,
            GlobalCooldownScalesWithHaste = globalCooldownScalesWithHaste,
            ChargeGrant = chargeGrant,
            CastTimeScalesWithHaste = castTimeScalesWithHaste,
            InterruptsSpell = interruptsSpell,
            Range = range,
            Radius = radius,
            Charges = charges,
            CastDuration = castDuration,
            ChannelDuration = channelDuration,
            ChannelTickInterval = channelTickInterval,
            Costs = costs,
        };

    private static CuratedSpell ApplyPatch(CuratedSpell curated, JsonObject delta)
    {
        var node = JsonSerializer.SerializeToNode(curated.Spell, SpellDbJsonOptions.Default)!.AsObject();
        foreach (var (key, value) in delta)
        {
            if (CurationKeys.Contains(key))
                continue;
            node[key] = value?.DeepClone();
        }
        var spell = node.Deserialize<Spell>(SpellDbJsonOptions.Default)!;

        var prov = new Dictionary<string, ProvenanceSource>(curated.Provenance.ByField, StringComparer.Ordinal);
        foreach (var (key, _) in delta)
            if (!CurationKeys.Contains(key))
                prov[key] = ProvenanceSource.Override;

        return curated with { Spell = spell, Provenance = new Provenance(prov) };
    }

    private static bool ClaimsSoleHero(JsonObject delta) =>
        delta.TryGetPropertyValue(SoleHeroKey, out var v) && v is JsonValue jv
            && jv.TryGetValue<bool>(out var claimed) && claimed;

    private static FSLID? ResolveClaim(List<CuratedSpell> spells, string scope, string member, JsonObject delta)
    {
        if (DeltaId(delta) is int id)
            return FSLID.FromNative(DeltaKind(delta) ?? new FSLID(id).Kind, new FSLID(id).NativeId);

        var idx = spells.FindIndex(s => s.Scope == scope && s.Member == member);
        return idx >= 0 ? spells[idx].FSLID : null;
    }

    private static IEnumerable<FSLID> ClaimedWithLinkedEffects(
        FSLID claimed, Dictionary<int, List<ExportEffect>> effectsByAbility)
    {
        yield return claimed;

        if (claimed.Kind != SpellKind.Ability || !effectsByAbility.TryGetValue(claimed.NativeId, out var effects))
            yield break;

        foreach (var effect in effects)
            yield return FSLID.FromNative(SpellKind.Effect, effect.Id);
    }

    private static int? DeltaId(JsonObject delta) =>
        delta.TryGetPropertyValue("id", out var v) && v is JsonValue jv && jv.TryGetValue<int>(out var id) ? id : null;

    private static SpellKind? DeltaKind(JsonObject delta) =>
        delta.TryGetPropertyValue("kind", out var v) && v is JsonValue jv && jv.TryGetValue<string>(out var s)
            && Enum.TryParse<SpellKind>(s, ignoreCase: true, out var kind) ? kind : null;

    private static (CuratedSpell Spell, IEnumerable<Gap> Gaps) EnrichById(
        string scope, string member, JsonObject delta, MergeInputs inputs)
    {
        var id = DeltaId(delta)!.Value;
        var kind = DeltaKind(delta) ?? new FSLID(id).Kind;
        var nativeId = new FSLID(id).NativeId;

        ExportAbility? ability = null;
        string? exportName = null;
        if (kind == SpellKind.Ability && inputs.Export.Abilities.TryGetValue(nativeId, out var abilityRecord))
        {
            ability = abilityRecord;
            exportName = abilityRecord.Name;
        }
        else if (kind == SpellKind.Effect && inputs.Export.Effects.TryGetValue(nativeId, out var effectRecord))
        {
            exportName = effectRecord.Name;
        }

        var abilityCategory = inputs.Export.CategoryFor(ability?.Category);
        var icon = inputs.Icons.IconFor(kind, nativeId) ?? string.Empty;

        var addedGaps = new List<Gap>();
        var costs = ability is not null ? Costs.Map(ability, addedGaps, scope, member) : EmptyCosts;
        var generation = GenerationFor(inputs, FSLID.FromNative(kind, nativeId), addedGaps, scope, member);
        var interruptsSpell = ability is not null && InterruptsSpell(
            ability,
            inputs.Export.Effects.Values.Where(effect => effect.PartOf is { Type: "ability" } owner && owner.Id == ability.Id));

        var prov = new ProvenanceBuilder()
            .Set("id", ProvenanceSource.Export)
            .Set("kind", ProvenanceSource.Export)
            .SetIf("name", exportName is not null, ProvenanceSource.Export)
            .SetIf("icon", icon.Length > 0, ProvenanceSource.Export)
            .SetIf("abilityCategory", abilityCategory.HasValue, ProvenanceSource.Export)
            .SetIf("cooldown", ability?.Cooldown is not null, ProvenanceSource.Export)
            .SetIf("cooldownScaling", ability?.CooldownScaling is not null, ProvenanceSource.Export)
            .SetIf("globalCooldown", ability?.GlobalCooldown is not null, ProvenanceSource.Export)
            .SetIf("globalCooldownScalesWithHaste", ability?.GlobalCooldownScalesWithHaste is not null, ProvenanceSource.Export)
            .SetIf("chargeGrant", ability?.HasteGrantedBy.Count > 0, ProvenanceSource.Export)
            .SetIf("castTimeScalesWithHaste", ability?.CastTimeScalesWithHaste == true, ProvenanceSource.Export)
            .SetIf("interruptsSpell", interruptsSpell, ProvenanceSource.Export)
            .SetIf("range", ability?.Range is not null, ProvenanceSource.Export)
            .SetIf("radius", ability?.Radius is not null, ProvenanceSource.Export)
            .Set("charges", ProvenanceSource.Export)
            .SetIf("castDuration", ability?.CastTime is not null, ProvenanceSource.Export)
            .SetIf("channelDuration", ability?.ChannelTime is not null, ProvenanceSource.Export)
            .SetIf("channelTickInterval", ability?.ChannelTick is not null, ProvenanceSource.Export)
            .SetIf("costs", costs.Count > 0, ProvenanceSource.Export)
            .SetIf("resourceGeneration", generation is not null, ProvenanceSource.Export);

        var baseSpell = BuildSpell(kind, nativeId, exportName ?? string.Empty, icon,
            cooldown: ability?.Cooldown,
            range: ability?.Range,
            radius: ability?.Radius,
            charges: ability?.ChargeCount ?? 1,
            castDuration: ability?.CastTime,
            channelDuration: ability?.ChannelTime,
            channelTickInterval: ability?.ChannelTick,
            costs: costs,
            abilityCategory: abilityCategory,
            resourceGeneration: generation,
            cooldownScaling: ability?.CooldownScaling,
            globalCooldown: ability?.GlobalCooldown,
            globalCooldownScalesWithHaste: ability?.GlobalCooldownScalesWithHaste,
            chargeGrant: ChargeGrantFor(inputs, ability, scope, member, addedGaps),
            castTimeScalesWithHaste: ability?.CastTimeScalesWithHaste == true ? true : null,
            interruptsSpell: interruptsSpell ? true : null);
        var curated = ApplyPatch(new CuratedSpell(scope, member, baseSpell, prov.Build()), delta);

        if (!MemberNaming.IsValidIdentifier(curated.Member))
            addedGaps.Add(new Gap(scope, curated.Member, GapKind.MissingName));
        if (string.IsNullOrEmpty(curated.Spell.Icon))
            addedGaps.Add(new Gap(scope, curated.Member, GapKind.MissingIcon));

        return (curated, addedGaps);
    }
}
