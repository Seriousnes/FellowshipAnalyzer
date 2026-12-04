using FellowshipAnalyzer.Core.Game;
using FellowshipAnalyzer.SpellData.Sources;

namespace FellowshipAnalyzer.SpellData.Model;

/// <summary>Classifies the kind of gap detected during a merge pass.</summary>
public enum GapKind
{
    /// <summary>A kit ability has no name, so no member name can be formed.</summary>
    MissingName,
    /// <summary>A spell was built with no icon from any source.</summary>
    MissingIcon,
    /// <summary>An override tried to add a new member but supplied no <c>id</c>.</summary>
    MissingId,
    /// <summary>An effect belongs to a kit ability but has no role, so no member name can be formed.</summary>
    UnresolvedEffect,
    /// <summary>An export resource name resolved to no ResourceTypes slot.</summary>
    UnknownResource,
    /// <summary>A scope that is not 'shared'/'items'/a hero name.</summary>
    UnknownScope,
    /// <summary>A description states an amount of a resource in a form no generation rule recognises.</summary>
    UnclaimedGeneration,
    /// <summary>A charge grant names no holder for the scope, or its description states no charge count.</summary>
    UnresolvedChargeGrant,
    /// <summary>Two tuning rows of one member share a generated identifier, or a row's identifier equals its member name.</summary>
    TuningNameCollision,
    /// <summary>A talents override names a hero scope or talent member the export slots no talent for.</summary>
    UnslottedTalentOverride,
}

/// <summary>
/// One numeric tuning row of a member. <paramref name="Container"/> is <c>spells</c>, <c>talents</c>,
/// <c>legendaries</c> or <c>glyphs</c>, and <paramref name="Key"/> is the row key as the export writes it.
/// </summary>
public record TuningRow(string Scope, string Container, string Member, string Key, ExportTuningValue Value);

/// <summary>A detected gap in the merged spell data.</summary>
public record Gap(string Scope, string Member, GapKind Kind);

/// <summary>The output of <see cref="MergeEngine.Run"/>: selected spells and detected gaps.</summary>
public record MergeResult(List<CuratedSpell> Spells, List<Gap> Gaps)
{
    /// <summary>
    /// Every classified damage school in the game-data export, keyed by FSLID and hero-independent,
    /// so an enemy ability resolves the same way a hero one does.
    /// </summary>
    public Dictionary<int, MagicSchool> Schools { get; init; } = [];

    /// <summary>
    /// The name the build stores for each rarity, keyed by tier, rather than the name it prints.
    /// Item and gem texture files end in that stored name, so a tier resolves its own icon.
    /// </summary>
    public Dictionary<int, string> Rarities { get; init; } = [];

    /// <summary>
    /// Item and gem textures the export draws once for every rarity rung, named without directory or
    /// extension. A texture absent from this set is drawn per rung and is addressed by a name ending
    /// in the rung's stored name.
    /// </summary>
    public SortedSet<string> TexturesSharedAcrossRungs { get; init; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The texture each dungeon is drawn with, keyed by the export's dungeon id. Fellowship Logs indexes
    /// its zone encounters by the same id, so a report's zone resolves its own icon.
    /// </summary>
    public Dictionary<int, string> Dungeons { get; init; } = [];

    /// <summary>
    /// Every augmentation's entity type and item modifier slot, keyed by the export's augmentation id.
    /// Fellowship Logs writes every augmentation on an item in one list, so the id is what selects the slot.
    /// </summary>
    public List<ExportAugmentation> Augmentations { get; init; } = [];

    /// <summary>
    /// Each effect's Haste, Haste rating, Cooldown Recovery and Cooldown Reduction modifiers, duration,
    /// maximum stacks and Cooldown Acceleration changes, keyed by the export's effect id and ordered by it.
    /// </summary>
    public List<ExportEffectData> EffectData { get; init; } = [];

    /// <summary>The rating curves of Critical Strike, Haste, Expertise and Spirit, in that order.</summary>
    public List<ExportRatingCurve> RatingCurves { get; init; } = [];

    /// <summary>
    /// Every talent the export slots to a hero, scoped by that hero's key. Talents are held apart from
    /// <see cref="Spells"/> because a talent often repeats the name of an ability or effect in the same
    /// hero's scope.
    /// </summary>
    public List<CuratedSpell> Talents { get; init; } = [];

    /// <summary>Every legendary item the export grants a power to, scoped by the hero that equips it.</summary>
    public List<CuratedLegendary> Legendaries { get; init; } = [];

    /// <summary>
    /// Every numeric tuning row of each selected spell, talent, legendary and glyph, ordered by scope
    /// (hero scopes ordinally, then <c>shared</c>, <c>items</c> and <c>glyphs</c>), container, member and row key.
    /// </summary>
    public List<TuningRow> Tuning { get; init; } = [];
}
