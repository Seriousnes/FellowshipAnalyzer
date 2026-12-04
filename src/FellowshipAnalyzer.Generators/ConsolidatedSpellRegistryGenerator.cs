using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace FellowshipAnalyzer.Generators;

/// <summary>
/// Emits every spell registry from the committed <c>data/spelldb.json</c> (scope → member → entry):
/// the central <c>Spells</c> trigger class (<c>shared</c> scope members + aggregate <c>All</c>),
/// the <c>Items</c> registry (<c>items</c> scope), and one <c>Spells</c> registry per hero scope. Each member is
/// typed by its <c>kind</c> (<c>ability</c>→<see cref="object"/> <c>Spell</c>, <c>effect</c>→<c>Effect</c>,
/// <c>talent</c>→<c>Talent</c>, <c>weapon</c>→<c>Weapon</c>).
/// </summary>
/// <remarks>
/// Stays dormant when no <c>spelldb.json</c> <c>AdditionalFile</c> is present; it returns without emitting anything.
/// </remarks>
[Generator]
public sealed class ConsolidatedSpellRegistryGenerator : IIncrementalGenerator
{
    private const string SpellsNamespace = "FellowshipAnalyzer.Core.Common.Spells";
    private const string ItemsNamespace = "FellowshipAnalyzer.Core.Common.Items";
    private const string AttributeName = "GenerateRegistryAttribute";
    private const string SpellDbFileName = "spelldb.json";
    internal const string SharedScope = "shared";
    private const string ItemsScope = "items";
    private const string SchoolsSection = "schools";
    private const string RaritiesSection = "rarities";
    private const string TalentsSection = "talents";
    private const string LegendariesSection = "legendaries";
    private const string TexturesSharedAcrossRungsSection = "texturesSharedAcrossRungs";
    private const string DungeonsSection = "dungeons";
    private const string AugmentationsSection = "augmentations";
    private const string EffectsSection = "effects";
    private const string RatingCurvesSection = "ratingCurves";
    private const string TuningSection = "tuning";
    private const string GlyphsScope = "glyphs";
    private const string EntityTypeName = "Fellowship.SDK.EntityType";
    private const string ModifierKindName = "Fellowship.SDK.ModifierKind";
    private const string EventsNamespace = "FellowshipAnalyzer.Core.Events";
    private const string GameNamespace = "FellowshipAnalyzer.Core.Game";
    private const int EffectOffset = 1_000_000;
    private const string GenerationKey = "resourceGeneration";
    private const string UniqueTalentIdKey = "uniqueTalentId";

    private static readonly Dictionary<string, (string TypeName, int Offset)> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ability"] = ("Spell", 0),
        ["effect"] = ("Effect", 1_000_000),
        ["talent"] = ("Talent", 2_000_000),
        ["weapon"] = ("Weapon", 3_000_000),
    };

    private static readonly HashSet<string> Sections = new(StringComparer.Ordinal)
    {
        TexturesSharedAcrossRungsSection, SchoolsSection, RaritiesSection, TalentsSection,
        LegendariesSection, DungeonsSection, AugmentationsSection, EffectsSection, RatingCurvesSection,
        TuningSection,
    };

    private static readonly DiagnosticDescriptor DuplicateMemberDescriptor = new(
        id: "FA0024",
        title: "Duplicate member name in spell scope",
        messageFormat: "Member '{0}' is defined more than once in scope '{1}'. Rename one to resolve the conflict.",
        category: "Registry",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnknownScopeDescriptor = new(
        id: "FA0005",
        title: "Unknown spell scope",
        messageFormat: "Scope '{0}' names no known registry; expected 'shared', 'items', or a hero name",
        category: "Registry",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor MissingIdDescriptor = new(
        id: "FA0006",
        title: "Spell member without id",
        messageFormat: "Member '{0}' in scope '{1}' has no 'id' and was skipped",
        category: "Registry",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnknownKindDescriptor = new(
        id: "FA0007",
        title: "Spell member with unresolvable kind",
        messageFormat: "Member '{0}' in scope '{1}' has kind '{2}' whose Spell subtype is not present in Core and was skipped",
        category: "Registry",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor DuplicateFSLIDDescriptor = new(
        id: "FA0008",
        title: "Duplicate spell FSLID",
        messageFormat: "FSLID {0} is produced by both '{1}' and '{2}'; keeping the first",
        category: "Registry",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnknownPropertyKeyDescriptor = new(
        id: "FA0009",
        title: "Spell entry key matches no Spell property",
        messageFormat: "Key '{0}' on member '{1}' in scope '{2}' matches no settable Spell property and was ignored",
        category: "Registry",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnknownCostKeyDescriptor = new(
        id: "FA0025",
        title: "Cost key matches no ResourceTypes member",
        messageFormat: "Cost key '{0}' on member '{1}' in scope '{2}' matches no ResourceTypes member and was ignored",
        category: "Registry",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor ScopeNotHeroNameDescriptor = new(
        id: "FA0023",
        title: "Spell scope is not a known hero",
        messageFormat: "Scope '{0}' is not 'shared', 'items', or a HeroName member",
        category: "Registry",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var centralTriggers = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) => IsPartialStaticClassWithAttributes(node),
                transform: static (ctx, ct) => GetCentralTrigger(ctx, ct))
            .Where(static t => t is not null)
            .Select(static (t, _) => t!)
            .Collect();

        var spellDb = SpellDbTexts(context);

        var combined = spellDb.Combine(centralTriggers).Combine(context.CompilationProvider);

        context.RegisterSourceOutput(combined, static (spc, data) =>
            Execute(spc, data.Left.Left, data.Left.Right, data.Right));
    }

    internal static IncrementalValueProvider<ImmutableArray<string>> SpellDbTexts(IncrementalGeneratorInitializationContext context) =>
        context.AdditionalTextsProvider
            .Where(static f => f.Path.Replace('\\', '/').EndsWith(SpellDbFileName, StringComparison.OrdinalIgnoreCase))
            .Select(static (f, ct) => f.GetText(ct)?.ToString())
            .Where(static s => !string.IsNullOrEmpty(s))
            .Select(static (s, _) => s!)
            .Collect();

    internal static Dictionary<string, int> RegistryMemberFslids(ImmutableArray<string> spellDbTexts)
    {
        var fslids = new Dictionary<string, int>(StringComparer.Ordinal);
        if (spellDbTexts.IsDefaultOrEmpty)
            return fslids;

        JsonValue root;
        try { root = JsonParser.Parse(spellDbTexts[0]); }
        catch { return fslids; }
        if (root.Object is not { } scopes)
            return fslids;

        foreach (var scopeName in SortedKeys(scopes))
        {
            if (Sections.Contains(scopeName) || scopes[scopeName].Object is not { } scopeObj)
                continue;
            if (!TryGetScopeTarget(scopeName, SpellsNamespace, "Spells", out var target))
                continue;

            var registryName = target.IsCentral ? SharedScope : target.Namespace + "." + target.ClassName;
            foreach (var memberName in SortedKeys(scopeObj))
            {
                if (scopeObj[memberName].Object is not { } entry
                    || !entry.TryGetValue("id", out var idValue) || idValue.Number is not { } idNum)
                    continue;

                var kind = entry.TryGetValue("kind", out var kindValue) && kindValue.String is { } ks ? ks : "ability";
                if (!Kinds.TryGetValue(kind, out var kindInfo))
                    continue;

                fslids[RegistryMemberKey(registryName, memberName)] = kindInfo.Offset + (int)Math.Round(idNum);
            }
        }

        return fslids;
    }

    internal static string RegistryMemberKey(string registryName, string memberName) => registryName + "." + memberName;

    private static bool TryGetScopeTarget(string scopeName, string centralNamespace, string centralClassName, out ScopeTarget target)
    {
        if (string.Equals(scopeName, SharedScope, StringComparison.OrdinalIgnoreCase))
        {
            target = new ScopeTarget(centralNamespace, centralClassName, "global::" + centralNamespace + "." + centralClassName, IsCentral: true);
            return true;
        }
        if (string.Equals(scopeName, ItemsScope, StringComparison.OrdinalIgnoreCase))
        {
            target = new ScopeTarget(ItemsNamespace, "Items", "global::" + ItemsNamespace + ".Items", IsCentral: false);
            return true;
        }
        if (IsValidIdentifierSeed(scopeName))
        {
            var ns = SpellsNamespace + "." + Pascal(scopeName);
            target = new ScopeTarget(ns, "Spells", "global::" + ns + ".Spells", IsCentral: false);
            return true;
        }
        target = default;
        return false;
    }

    private static bool IsPartialStaticClassWithAttributes(SyntaxNode node)
    {
        if (node is not ClassDeclarationSyntax classDecl || classDecl.AttributeLists.Count == 0)
            return false;

        bool isPartial = false;
        bool isStatic = false;
        foreach (var modifier in classDecl.Modifiers)
        {
            if (modifier.IsKind(SyntaxKind.PartialKeyword)) isPartial = true;
            if (modifier.IsKind(SyntaxKind.StaticKeyword)) isStatic = true;
        }

        return isPartial && isStatic;
    }

    private static CentralTriggerInfo? GetCentralTrigger(GeneratorSyntaxContext ctx, CancellationToken ct)
    {
        var classDecl = (ClassDeclarationSyntax)ctx.Node;
        if (ctx.SemanticModel.GetDeclaredSymbol(classDecl, ct) is not INamedTypeSymbol symbol)
            return null;

        bool isTrigger = false;
        foreach (var attr in symbol.GetAttributes())
        {
            if (attr.AttributeClass?.Name == AttributeName &&
                attr.AttributeClass.IsGenericType &&
                attr.AttributeClass.TypeArguments.Length == 1)
            {
                isTrigger = true;
                break;
            }
        }

        if (!isTrigger)
            return null;

        var members = ImmutableArray.CreateBuilder<CentralMember>();
        foreach (var member in symbol.GetMembers())
        {
            if (member is not IPropertySymbol prop || !prop.IsStatic || prop.GetMethod is null)
                continue;
            if (!HasFslidProperty(prop.Type))
                continue;
            if (!TryComputeFslid(prop, ct, out var guid))
                continue;

            members.Add(new CentralMember(prop.Name, GlobalName(prop.Type), guid));
        }

        return new CentralTriggerInfo(symbol.Name, NamespaceOf(symbol), members.ToImmutable());
    }

    private static void Execute(
        SourceProductionContext spc,
        ImmutableArray<string> spellDbTexts,
        ImmutableArray<CentralTriggerInfo> centralTriggers,
        Compilation compilation)
    {
        if (spellDbTexts.IsDefaultOrEmpty)
            return;

        JsonValue root;
        try { root = JsonParser.Parse(spellDbTexts[0]); }
        catch { return; }
        if (root.Object is not { } scopes)
            return;

        var central = centralTriggers.IsDefaultOrEmpty ? null : centralTriggers[0];
        var centralNamespace = central?.Namespace ?? SpellsNamespace;
        var centralClassName = central?.ClassName ?? "Spells";
        var centralGlobalName = "global::" + centralNamespace + "." + centralClassName;

        var spellType = compilation.GetTypeByMetadataName(SpellsNamespace + ".Spell");
        var kindTypes = new Dictionary<string, KindInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var kind in Kinds)
            kindTypes[kind.Key] = new KindInfo(kind.Value.TypeName, kind.Value.Offset,
                compilation.GetTypeByMetadataName(SpellsNamespace + "." + kind.Value.TypeName));

        var schema = BuildSchema(compilation, spellType);
        var heroNames = BuildHeroNameSet(compilation);

        var sharedMembers = new List<EmitMember>();
        var registries = new List<RegistryModel>();

        var allEntries = new List<AllEntry>();
        var fslidOwners = new Dictionary<int, string>();
        var lcaTypes = new List<ITypeSymbol>();

        if (central is not null)
        {
            foreach (var hand in central.Members)
            {
                RecordEntry(spc, allEntries, fslidOwners, lcaTypes, centralGlobalName, hand.Name, hand.FSLID,
                    ResolveType(compilation, hand.GlobalTypeName), centralGlobalName + "." + hand.Name);
            }
        }

        Dictionary<string, JsonValue>? schoolEntries = null;
        Dictionary<string, JsonValue>? rarityEntries = null;
        List<JsonValue>? sharedTextureEntries = null;
        Dictionary<string, JsonValue>? talentHeroes = null;
        Dictionary<string, JsonValue>? legendaryHeroes = null;
        Dictionary<string, JsonValue>? dungeonEntries = null;
        Dictionary<string, JsonValue>? augmentationEntries = null;
        Dictionary<string, JsonValue>? effectEntries = null;
        Dictionary<string, JsonValue>? ratingCurveEntries = null;
        Dictionary<string, JsonValue>? tuningEntries = null;

        foreach (var scopeName in SortedKeys(scopes))
        {
            if (string.Equals(scopeName, TexturesSharedAcrossRungsSection, StringComparison.Ordinal))
            {
                sharedTextureEntries = scopes[scopeName].Array;
                continue;
            }

            if (scopes[scopeName].Object is not { } scopeObj)
                continue;

            if (string.Equals(scopeName, SchoolsSection, StringComparison.Ordinal))
            {
                schoolEntries = scopeObj;
                continue;
            }

            if (string.Equals(scopeName, RaritiesSection, StringComparison.Ordinal))
            {
                rarityEntries = scopeObj;
                continue;
            }

            if (string.Equals(scopeName, TalentsSection, StringComparison.Ordinal))
            {
                talentHeroes = scopeObj;
                continue;
            }

            if (string.Equals(scopeName, LegendariesSection, StringComparison.Ordinal))
            {
                legendaryHeroes = scopeObj;
                continue;
            }

            if (string.Equals(scopeName, DungeonsSection, StringComparison.Ordinal))
            {
                dungeonEntries = scopeObj;
                continue;
            }

            if (string.Equals(scopeName, AugmentationsSection, StringComparison.Ordinal))
            {
                augmentationEntries = scopeObj;
                continue;
            }

            if (string.Equals(scopeName, EffectsSection, StringComparison.Ordinal))
            {
                effectEntries = scopeObj;
                continue;
            }

            if (string.Equals(scopeName, RatingCurvesSection, StringComparison.Ordinal))
            {
                ratingCurveEntries = scopeObj;
                continue;
            }

            if (string.Equals(scopeName, TuningSection, StringComparison.Ordinal))
            {
                tuningEntries = scopeObj;
                continue;
            }

            if (!TryGetScopeTarget(scopeName, centralNamespace, centralClassName, out var target))
            {
                spc.ReportDiagnostic(Diagnostic.Create(UnknownScopeDescriptor, Location.None, scopeName));
                continue;
            }

            if (!target.IsCentral && target.Namespace != ItemsNamespace && heroNames is not null && !heroNames.Contains(Pascal(scopeName)))
                spc.ReportDiagnostic(Diagnostic.Create(ScopeNotHeroNameDescriptor, Location.None, scopeName));

            var members = new List<EmitMember>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var memberName in SortedKeys(scopeObj))
            {
                if (scopeObj[memberName].Object is not { } entry)
                    continue;

                if (!seen.Add(memberName))
                {
                    spc.ReportDiagnostic(Diagnostic.Create(DuplicateMemberDescriptor, Location.None, memberName, scopeName));
                    continue;
                }

                if (!entry.TryGetValue("id", out var idValue) || idValue.Number is not { } idNum)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(MissingIdDescriptor, Location.None, memberName, scopeName));
                    continue;
                }

                var id = (int)Math.Round(idNum);
                var kind = entry.TryGetValue("kind", out var kindValue) && kindValue.String is { } ks ? ks : "ability";

                if (!kindTypes.TryGetValue(kind, out var kindInfo) || kindInfo.Type is null)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(UnknownKindDescriptor, Location.None, memberName, scopeName, kind));
                    continue;
                }

                var guid = kindInfo.Offset + id;
                var initLines = BuildInitLines(spc, scopeName, memberName, id, entry, schema);
                members.Add(new EmitMember(kindInfo.TypeName, memberName, guid, initLines));

                RecordEntry(spc, allEntries, fslidOwners, lcaTypes, target.GlobalName, memberName, guid,
                    kindInfo.Type, target.GlobalName + "." + memberName);
            }

            if (target.IsCentral)
                sharedMembers.AddRange(members);
            else
                registries.Add(new RegistryModel(target.Namespace, target.ClassName, members));
        }

        var lca = ComputeLcaType(lcaTypes) ?? spellType;
        var lcaGlobalName = lca is not null ? GlobalName(lca) : "global::" + SpellsNamespace + ".Spell";

        foreach (var registry in registries)
            EmitRegistry(spc, registry);

        EmitCentral(spc, centralNamespace, centralClassName, central, sharedMembers, allEntries, lcaGlobalName);

        if (schoolEntries is not null && compilation.GetTypeByMetadataName(GameNamespace + ".MagicSchool") is not null)
            EmitSchools(spc, schoolEntries);

        if (rarityEntries is not null)
            EmitRarities(spc, rarityEntries);

        if (sharedTextureEntries is not null)
            EmitItemTexture(spc, sharedTextureEntries);

        if (dungeonEntries is not null)
            EmitDungeons(spc, dungeonEntries);

        if (augmentationEntries is not null
            && compilation.GetTypeByMetadataName(EntityTypeName) is { } entityType
            && compilation.GetTypeByMetadataName(ModifierKindName) is { } modifierKind)
            EmitAugmentations(spc, augmentationEntries, entityType, modifierKind);

        EmitEffectData(spc, effectEntries ?? []);
        EmitRatingCurves(spc, ratingCurveEntries ?? []);

        if (tuningEntries is not null)
            EmitTuning(spc, tuningEntries, centralNamespace);

        if (talentHeroes is not null)
            EmitTalents(spc, talentHeroes, kindTypes["talent"], schema, heroNames);

        if (legendaryHeroes is not null)
            EmitLegendaries(spc, legendaryHeroes, heroNames);
    }

    private static readonly (string Container, string ClassName, string Subject)[] TuningClasses =
    [
        ("spells", "SpellTuning", "spells"),
        ("talents", "TalentTuning", "talents"),
        ("legendaries", "LegendaryTuning", "legendary powers"),
    ];

    /// <summary>
    /// Emits one <c>static</c> class per tuning container of each scope, with one nested <c>static</c> class per
    /// member and one constant per numeric tuning row. A row whose generated identifier repeats within its
    /// member, or equals the member name, is left out.
    /// </summary>
    private static void EmitTuning(
        SourceProductionContext spc,
        Dictionary<string, JsonValue> scopes,
        string centralNamespace)
    {
        foreach (var scopeName in SortedKeys(scopes))
        {
            if (scopes[scopeName].Object is not { } containers)
                continue;

            if (string.Equals(scopeName, GlyphsScope, StringComparison.Ordinal))
            {
                if (containers.TryGetValue("glyphs", out var glyphs) && glyphs.Object is { } glyphMembers)
                    EmitTuningClass(spc, GameNamespace, "GlyphTuning", "glyphs", glyphMembers);
                continue;
            }

            string ns;
            string subjectOwner;
            var isHero = false;
            if (string.Equals(scopeName, SharedScope, StringComparison.Ordinal))
            {
                ns = centralNamespace;
                subjectOwner = "the shared scope";
            }
            else if (string.Equals(scopeName, ItemsScope, StringComparison.Ordinal))
            {
                ns = ItemsNamespace;
                subjectOwner = "items";
            }
            else if (IsValidIdentifierSeed(scopeName))
            {
                ns = SpellsNamespace + "." + Pascal(scopeName);
                subjectOwner = Pascal(scopeName);
                isHero = true;
            }
            else
            {
                spc.ReportDiagnostic(Diagnostic.Create(UnknownScopeDescriptor, Location.None, scopeName));
                continue;
            }

            foreach (var (container, className, subject) in TuningClasses)
            {
                if (!isHero && container != "spells")
                    continue;

                if (containers.TryGetValue(container, out var members) && members.Object is { } memberRows)
                    EmitTuningClass(spc, ns, className, subjectOwner + "'s " + subject, memberRows);
            }
        }
    }

    private static void EmitTuningClass(
        SourceProductionContext spc,
        string ns,
        string className,
        string description,
        Dictionary<string, JsonValue> members)
    {
        var body = new StringBuilder();

        foreach (var memberName in SortedKeys(members))
        {
            if (!IsValidIdentifierSeed(memberName) || members[memberName].Object is not { } rows)
                continue;

            var constants = new StringBuilder();
            var identifiers = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var key in rows.Keys)
            {
                var identifier = TuningIdentifier(key);
                identifiers[identifier] = identifiers.TryGetValue(identifier, out var count) ? count + 1 : 1;
            }

            foreach (var key in SortedKeys(rows))
            {
                var identifier = TuningIdentifier(key);
                if (identifier.Length == 0 || identifiers[identifier] > 1 || identifier == memberName)
                    continue;

                var name = SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None ? "@" + identifier : identifier;
                var summary = "        /// <summary>Tuning row <c>" + XmlEscape(key) + "</c>.</summary>";

                if (rows[key].Number is { } number)
                {
                    constants.AppendLine(summary);
                    constants.AppendLine("        public const double " + name + " = " + Fmt(number) + ";");
                }
                else if (rows[key].Array is { Count: > 0 } array && array.TrueForAll(item => item.Number is not null))
                {
                    constants.AppendLine(summary);
                    constants.AppendLine("        public static global::System.ReadOnlySpan<double> " + name + " => ["
                        + string.Join(", ", array.Select(item => Fmt(item.Number!.Value))) + "];");
                }
            }

            if (constants.Length == 0)
                continue;

            body.AppendLine("    /// <summary>Tuning values of <c>" + memberName + "</c>.</summary>");
            body.AppendLine("    public static class " + (SyntaxFacts.GetKeywordKind(memberName) != SyntaxKind.None ? "@" + memberName : memberName));
            body.AppendLine("    {");
            body.Append(constants);
            body.AppendLine("    }");
            body.AppendLine();
        }

        if (body.Length == 0)
            return;

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace " + ns + ";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>Numeric tuning values of " + XmlEscape(description) + ", generated from <c>data/spelldb.json</c>.</summary>");
        sb.AppendLine("public static class " + className);
        sb.AppendLine("{");
        sb.Append(body.ToString().TrimEnd('\r', '\n'));
        sb.AppendLine();
        sb.AppendLine("}");

        spc.AddSource(HintName(ns, className), sb.ToString());
    }

    private static string TuningIdentifier(string key)
    {
        var sb = new StringBuilder(key.Length + 1);
        foreach (var c in key)
        {
            if (c == '.')
                sb.Append('_');
            else if (c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_')
                sb.Append(c);
        }

        if (sb.Length > 0 && sb[0] >= '0' && sb[0] <= '9')
            sb.Insert(0, '_');
        return sb.ToString();
    }

    /// <summary>
    /// Emits the dungeon id → texture lookup, as a switch over the id. Fellowship Logs indexes its zone
    /// encounters by the same id the export gives a dungeon.
    /// </summary>
    private static void EmitDungeons(SourceProductionContext spc, Dictionary<string, JsonValue> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace " + GameNamespace + ";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// The texture each dungeon is drawn with, generated from <c>data/spelldb.json</c> and keyed by the");
        sb.AppendLine("/// id Fellowship Logs writes as a report's zone encounter.");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static class Dungeons");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// The texture for the dungeon at <paramref name=\"id\"/>, or <see langword=\"null\"/> when the");
        sb.AppendLine("    /// export declares no such dungeon.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static string? IconFor(int id) => id switch");
        sb.AppendLine("    {");

        foreach (var key in entries.Keys.OrderBy(k => int.TryParse(k, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue))
        {
            if (!int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                continue;
            if (entries[key].String is not { } icon || string.IsNullOrWhiteSpace(icon))
                continue;

            sb.AppendLine("        " + id.ToString(CultureInfo.InvariantCulture)
                + " => \"" + icon.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\",");
        }

        sb.AppendLine("        _ => null,");
        sb.AppendLine("    };");
        sb.AppendLine("}");

        spc.AddSource(HintName(GameNamespace, "Dungeons"), sb.ToString());
    }

    /// <summary>
    /// Emits the augmentation id → entity type and item modifier slot lookups, as switches over the id. A
    /// name the codex SDK's enum does not declare is left out, so the lookup reads it as unknown.
    /// </summary>
    private static void EmitAugmentations(
        SourceProductionContext spc,
        Dictionary<string, JsonValue> entries,
        INamedTypeSymbol entityType,
        INamedTypeSymbol modifierKind)
    {
        var typeMembers = new HashSet<string>(entityType.GetMembers().OfType<IFieldSymbol>().Select(f => f.Name), StringComparer.Ordinal);
        var modifierMembers = new HashSet<string>(modifierKind.GetMembers().OfType<IFieldSymbol>().Select(f => f.Name), StringComparer.Ordinal);
        var types = new StringBuilder();
        var modifiers = new StringBuilder();

        foreach (var key in entries.Keys.OrderBy(k => int.TryParse(k, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue))
        {
            if (!int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || entries[key].Object is not { } entry)
                continue;

            var number = id.ToString(CultureInfo.InvariantCulture);

            if (entry.TryGetValue("type", out var typeValue) && typeValue.String is { } type && typeMembers.Contains(type))
                types.AppendLine("        " + number + " => global::" + EntityTypeName + "." + type + ",");

            if (entry.TryGetValue("modifier", out var modifierValue) && modifierValue.String is { } modifier && modifierMembers.Contains(modifier))
                modifiers.AppendLine("        " + number + " => global::" + ModifierKindName + "." + modifier + ",");
        }

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace " + GameNamespace + ";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// Each augmentation's entity type and item modifier slot, generated from <c>data/spelldb.json</c> and");
        sb.AppendLine("/// keyed by the augmentation's native id.");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static class Augmentations");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// The entity type of the augmentation at <paramref name=\"id\"/>, or <see langword=\"null\"/> when the");
        sb.AppendLine("    /// export declares no such augmentation.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static global::" + EntityTypeName + "? TypeOf(int id) => id switch");
        sb.AppendLine("    {");
        sb.Append(types);
        sb.AppendLine("        _ => null,");
        sb.AppendLine("    };");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// The item modifier slot holding the augmentation at <paramref name=\"id\"/>, or <see langword=\"null\"/>");
        sb.AppendLine("    /// when no modifier slot holds it.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static global::" + ModifierKindName + "? ModifierOf(int id) => id switch");
        sb.AppendLine("    {");
        sb.Append(modifiers);
        sb.AppendLine("        _ => null,");
        sb.AppendLine("    };");
        sb.AppendLine("}");

        spc.AddSource(HintName(GameNamespace, "Augmentations"), sb.ToString());
    }

    /// <summary>
    /// Emits the effect id → Haste, Haste rating, Cooldown Recovery and Cooldown Reduction modifiers,
    /// duration, maximum stacks and Cooldown Acceleration lookups, as switches over the native effect id.
    /// </summary>
    private static void EmitEffectData(SourceProductionContext spc, Dictionary<string, JsonValue> entries)
    {
        var effects = new List<(int Id, Dictionary<string, JsonValue> Entry)>();
        foreach (var key in entries.Keys)
            if (int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && entries[key].Object is { } entry)
                effects.Add((id, entry));
        effects.Sort((left, right) => left.Id.CompareTo(right.Id));

        var members = new StringBuilder();
        var modifierArms = new StringBuilder();
        var durationArms = new StringBuilder();
        var stackArms = new StringBuilder();
        var accelerationArms = new StringBuilder();
        var ids = new List<string>();

        foreach (var (id, entry) in effects)
        {
            var number = id.ToString(CultureInfo.InvariantCulture);
            ids.Add(number);

            if (entry.TryGetValue("modifiers", out var modifiersValue) && modifiersValue.Array is { Count: > 0 } modifiers)
            {
                var items = new List<string>();
                foreach (var modifier in modifiers)
                {
                    if (modifier.Object is not { } values
                        || !values.TryGetValue("attribute", out var attribute) || attribute.String is not { } attributeName
                        || !values.TryGetValue("op", out var op) || op.String is not { } opName
                        || !IsValidIdentifierSeed(attributeName) || !IsValidIdentifierSeed(opName))
                        continue;

                    var value = values.TryGetValue("value", out var valueNode) && valueNode.Number is { } valueNumber ? Fmt(valueNumber) : "null";
                    var coefficient = values.TryGetValue("coefficient", out var coefficientNode) && coefficientNode.Number is { } coefficientNumber ? Fmt(coefficientNumber) : "null";
                    var ranks = "null";
                    if (values.TryGetValue("ranks", out var ranksNode) && ranksNode.Array is { Count: > 0 } rankList)
                        ranks = "new double[] { " + string.Join(", ", rankList.Where(rank => rank.Number is not null).Select(rank => Fmt(rank.Number!.Value))) + " }";

                    items.Add("new AttributeModifier(StatAttribute." + attributeName + ", ModifierOp." + opName + ", " + value + ", " + ranks + ", " + coefficient + ")");
                }

                if (items.Count > 0)
                {
                    members.AppendLine("    private static readonly AttributeModifier[] Modifiers" + number + " = [" + string.Join(", ", items) + "];");
                    modifierArms.AppendLine("            case " + number + ": return Modifiers" + number + ";");
                }
            }

            if (entry.TryGetValue("duration", out var durationValue) && durationValue.Number is { } duration)
                durationArms.AppendLine("        " + number + " => " + Fmt(duration) + ",");

            if (entry.TryGetValue("maxStacks", out var stacksValue) && stacksValue.Number is { } stacks)
                stackArms.AppendLine("        " + number + " => " + ((int)Math.Round(stacks)).ToString(CultureInfo.InvariantCulture) + ",");

            if (entry.TryGetValue("cooldownAccelerations", out var accelerationsValue) && accelerationsValue.Array is { Count: > 0 } accelerations)
            {
                var items = new List<string>();
                foreach (var acceleration in accelerations)
                {
                    if (acceleration.Object is { } change
                        && change.TryGetValue("ability", out var ability) && ability.Number is { } abilityId
                        && change.TryGetValue("value", out var changeValue) && changeValue.Number is { } changeNumber)
                        items.Add("new CooldownAccelerationChange(" + ((int)Math.Round(abilityId)).ToString(CultureInfo.InvariantCulture) + ", " + Fmt(changeNumber) + ")");
                }

                if (items.Count > 0)
                {
                    members.AppendLine("    private static readonly CooldownAccelerationChange[] Accelerations" + number + " = [" + string.Join(", ", items) + "];");
                    accelerationArms.AppendLine("            case " + number + ": return Accelerations" + number + ";");
                }
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace " + GameNamespace + ";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// Each effect's Haste, Haste rating, Cooldown Recovery and Cooldown Reduction modifiers, duration,");
        sb.AppendLine("/// maximum stacks and Cooldown Acceleration changes, generated from <c>data/spelldb.json</c> and keyed by");
        sb.AppendLine("/// the effect's native id, which has no million-range offset.");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static class EffectData");
        sb.AppendLine("{");
        sb.Append(members);
        sb.AppendLine("    private static readonly int[] Ids = [" + string.Join(", ", ids) + "];");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>Every effect id the data covers, in ascending order.</summary>");
        sb.AppendLine("    public static global::System.ReadOnlySpan<int> EffectIds => Ids;");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// The Haste, Haste rating, Cooldown Recovery and Cooldown Reduction modifiers of the effect at");
        sb.AppendLine("    /// <paramref name=\"effectId\"/>; empty when the effect has none.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static global::System.ReadOnlySpan<AttributeModifier> ModifiersOf(int effectId)");
        sb.AppendLine("    {");
        sb.AppendLine("        switch (effectId)");
        sb.AppendLine("        {");
        sb.Append(modifierArms);
        sb.AppendLine("            default: return default;");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// The duration in seconds of the effect at <paramref name=\"effectId\"/>, or <see langword=\"null\"/>");
        sb.AppendLine("    /// when the effect has no duration.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static double? DurationOf(int effectId) => effectId switch");
        sb.AppendLine("    {");
        sb.Append(durationArms);
        sb.AppendLine("        _ => null,");
        sb.AppendLine("    };");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// The maximum stacks of the effect at <paramref name=\"effectId\"/>, or <see langword=\"null\"/> when");
        sb.AppendLine("    /// the effect has one stack.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static int? MaxStacksOf(int effectId) => effectId switch");
        sb.AppendLine("    {");
        sb.Append(stackArms);
        sb.AppendLine("        _ => null,");
        sb.AppendLine("    };");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// The Cooldown Acceleration the effect at <paramref name=\"effectId\"/> gives named abilities; empty when");
        sb.AppendLine("    /// the effect gives none.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static global::System.ReadOnlySpan<CooldownAccelerationChange> CooldownAccelerationsOf(int effectId)");
        sb.AppendLine("    {");
        sb.AppendLine("        switch (effectId)");
        sb.AppendLine("        {");
        sb.Append(accelerationArms);
        sb.AppendLine("            default: return default;");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        spc.AddSource(HintName(GameNamespace, "EffectData"), sb.ToString());
    }

    /// <summary>
    /// Emits the rating curve of each secondary stat as one <see langword="static"/> <see langword="readonly"/>
    /// instance. A stat the section does not state reads as a curve with no rating conversion.
    /// </summary>
    private static void EmitRatingCurves(SourceProductionContext spc, Dictionary<string, JsonValue> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace " + GameNamespace + ";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// The rating curve of each secondary stat, generated from <c>data/spelldb.json</c>.");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static class RatingCurves");
        sb.AppendLine("{");

        var stats = new[] { ("CritChance", "Critical Strike"), ("Haste", "Haste"), ("Expertise", "Expertise"), ("Spirit", "Spirit") };
        for (var index = 0; index < stats.Length; index++)
        {
            var (stat, display) = stats[index];
            var baseMultiplier = "0";
            var finalPenalty = "0";
            var brackets = new List<string>();

            if (entries.TryGetValue(stat, out var curveValue) && curveValue.Object is { } curve)
            {
                if (curve.TryGetValue("baseStatMultiplier", out var multiplier) && multiplier.Number is { } multiplierNumber)
                    baseMultiplier = Fmt(multiplierNumber);
                if (curve.TryGetValue("finalPenaltyPercentage", out var penalty) && penalty.Number is { } penaltyNumber)
                    finalPenalty = Fmt(penaltyNumber);
                if (curve.TryGetValue("brackets", out var bracketsValue) && bracketsValue.Array is { } bracketList)
                {
                    foreach (var bracket in bracketList)
                    {
                        if (bracket.Object is { } fields
                            && fields.TryGetValue("maxBracketValue", out var max) && max.Number is { } maxNumber
                            && fields.TryGetValue("penaltyPercentage", out var bracketPenalty) && bracketPenalty.Number is { } bracketPenaltyNumber)
                            brackets.Add("(" + Fmt(maxNumber) + ", " + Fmt(bracketPenaltyNumber) + ")");
                    }
                }
            }

            if (index > 0)
                sb.AppendLine();
            sb.AppendLine("    /// <summary>The rating curve of " + display + ".</summary>");
            sb.AppendLine("    public static RatingCurve " + stat + " { get; } = new("
                + baseMultiplier + ", [" + string.Join(", ", brackets) + "], " + finalPenalty + ");");
        }

        sb.AppendLine("}");

        spc.AddSource(HintName(GameNamespace, "RatingCurves"), sb.ToString());
    }

    /// <summary>
    /// Emits the test for a texture the build draws once for every rarity rung, as a switch over the
    /// texture name. Textures drawn per rung outnumber them many times over, so an unlisted name reads
    /// as drawn per rung.
    /// </summary>
    private static void EmitItemTexture(SourceProductionContext spc, List<JsonValue> entries)
    {
        var shared = entries
            .Select(entry => entry.String)
            .Where(name => !string.IsNullOrEmpty(name))
            .Select(name => name!)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        var texture = new StringBuilder();
        texture.AppendLine("// <auto-generated />");
        texture.AppendLine("#nullable enable");
        texture.AppendLine();
        texture.AppendLine("namespace " + GameNamespace + ";");
        texture.AppendLine();
        texture.AppendLine("/// <summary>");
        texture.AppendLine("/// How the build draws item and gem textures, generated from <c>data/spelldb.json</c>.");
        texture.AppendLine("/// </summary>");
        texture.AppendLine("public static class ItemTexture");
        texture.AppendLine("{");
        texture.AppendLine("    /// <summary>");
        texture.AppendLine("    /// Whether <paramref name=\"texture\"/> is drawn once per rarity rung, and so is addressed by");
        texture.AppendLine("    /// a name ending in the rung's stored name. A texture shared across every rung is not.");
        texture.AppendLine("    /// </summary>");
        texture.AppendLine("    public static bool IsDrawnPerRung(global::System.ReadOnlySpan<char> texture) => texture switch");
        texture.AppendLine("    {");
        foreach (var name in shared)
            texture.AppendLine("        \"" + name.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\" => false,");
        texture.AppendLine("        _ => true,");
        texture.AppendLine("    };");
        texture.AppendLine("}");

        spc.AddSource(HintName(GameNamespace, "ItemTexture"), texture.ToString());
    }

    private static void EmitRarities(SourceProductionContext spc, Dictionary<string, JsonValue> entries)
    {
        var names = new List<string>();
        foreach (var key in entries.Keys)
        {
            if (!int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tier) || tier < 0)
                continue;
            if (entries[key].String is not { } name || string.IsNullOrWhiteSpace(name))
                continue;

            while (names.Count <= tier)
                names.Add(string.Empty);
            names[tier] = name;
        }

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace " + GameNamespace + ";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// The name the build stores for each rarity tier, generated from <c>data/spelldb.json</c>, rather");
        sb.AppendLine("/// than the one it prints, because item and gem texture files end in it.");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static class ItemRarities");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>The highest tier declared.</summary>");
        sb.AppendLine("    public const int TopTier = " + (names.Count - 1).ToString(CultureInfo.InvariantCulture) + ";");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// The stored name for <paramref name=\"tier\"/>, or an empty string when there is no");
        sb.AppendLine("    /// such tier.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static string NameFor(int tier) =>");
        sb.AppendLine("        (uint)tier < (uint)Names.Length ? Names[tier] : string.Empty;");
        sb.AppendLine();
        sb.AppendLine("    private static readonly string[] Names =");
        sb.AppendLine("    [");
        foreach (var name in names)
            sb.AppendLine("        \"" + name.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\",");
        sb.AppendLine("    ];");
        sb.AppendLine("}");

        spc.AddSource(HintName(GameNamespace, "ItemRarities"), sb.ToString());
    }

    /// <summary>
    /// Emits the FSLID → damage school lookup as one dense byte table per FSLID range, indexed by
    /// native id. A direct index costs no search and no static constructor: the compiler lays each
    /// table down as a metadata blob a <c>ReadOnlySpan&lt;byte&gt;</c> points straight at.
    /// </summary>
    private static void EmitSchools(SourceProductionContext spc, Dictionary<string, JsonValue> entries)
    {
        var abilities = new List<byte>();
        var effects = new List<byte>();
        var ordinalByText = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var texts = new List<string>();

        foreach (var key in entries.Keys)
        {
            if (!int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fslid))
                continue;
            if (entries[key].String is not { } text || string.IsNullOrWhiteSpace(text))
                continue;

            if (!ordinalByText.TryGetValue(text, out var school))
            {
                texts.Add(text);
                school = (byte)texts.Count;
                ordinalByText[text] = school;
            }

            var table = fslid >= EffectOffset ? effects : abilities;
            var native = fslid >= EffectOffset ? fslid - EffectOffset : fslid;
            if (native < 0)
                continue;
            while (table.Count <= native)
                table.Add(0);
            table[native] = school;
        }

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace " + SpellsNamespace + ";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// The damage school every classified ability and effect deals in, generated from");
        sb.AppendLine("/// <c>data/spelldb.json</c> and shared by every hero.");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static class SpellSchools");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// The damage school <paramref name=\"id\"/> deals in, or the default <see cref=\"global::" +
                      GameNamespace + ".MagicSchool\"/>");
        sb.AppendLine("    /// when the game data does not classify it.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static global::" + GameNamespace + ".MagicSchool For(global::" +
                      SpellsNamespace + ".FSLID id)");
        sb.AppendLine("    {");
        sb.AppendLine("        var kind = id.Kind;");
        sb.AppendLine("        if (kind != global::" + SpellsNamespace + ".SpellKind.Ability" +
                      " && kind != global::" + SpellsNamespace + ".SpellKind.Effect)");
        sb.AppendLine("            return default;");
        sb.AppendLine();
        sb.AppendLine("        var table = kind == global::" + SpellsNamespace + ".SpellKind.Ability ? Abilities : Effects;");
        sb.AppendLine("        var native = id.NativeId;");
        sb.AppendLine("        return (uint)native < (uint)table.Length");
        sb.AppendLine("            ? Resolve(table[native])");
        sb.AppendLine("            : default;");
        sb.AppendLine("    }");
        sb.AppendLine();
        AppendResolve(sb, texts);
        sb.AppendLine();
        AppendTable(sb, "Abilities", abilities);
        sb.AppendLine();
        AppendTable(sb, "Effects", effects);
        sb.AppendLine("}");

        spc.AddSource(HintName(SpellsNamespace, "SpellSchools"), sb.ToString());
    }

    private static void AppendTable(StringBuilder sb, string name, List<byte> table)
    {
        sb.AppendLine("    private static global::System.ReadOnlySpan<byte> " + name + " => new byte[]");
        sb.AppendLine("    {");
        for (var i = 0; i < table.Count; i += 32)
        {
            var line = new StringBuilder("        ");
            for (var j = i; j < table.Count && j < i + 32; j++)
            {
                line.Append(table[j].ToString(CultureInfo.InvariantCulture));
                line.Append(',');
            }
            sb.AppendLine(line.ToString());
        }
        sb.AppendLine("    };");
    }

    private static void AppendResolve(StringBuilder sb, List<string> texts)
    {
        sb.AppendLine("    private static global::" + GameNamespace + ".MagicSchool Resolve(byte ordinal) => ordinal switch");
        sb.AppendLine("    {");
        for (var i = 0; i < texts.Count; i++)
            sb.AppendLine("        " + (i + 1).ToString(CultureInfo.InvariantCulture) + " => " + SchoolExpression(texts[i]) + ",");
        sb.AppendLine("        _ => default,");
        sb.AppendLine("    };");
    }

    private static string SchoolExpression(string text)
    {
        var sb = new StringBuilder();
        foreach (var part in text.Split('/'))
        {
            var token = part.Trim();
            if (token.Length == 0) continue;
            if (sb.Length > 0) sb.Append(" | ");
            sb.Append("global::").Append(GameNamespace).Append(".MagicSchool.").Append(token);
        }
        return sb.Length == 0 ? "default" : sb.ToString();
    }

    private static void RecordEntry(
        SourceProductionContext spc,
        List<AllEntry> allEntries,
        Dictionary<int, string> fslidOwners,
        List<ITypeSymbol> lcaTypes,
        string containerGlobalName,
        string memberName,
        int guid,
        ITypeSymbol? type,
        string memberAccess)
    {
        if (fslidOwners.TryGetValue(guid, out var existing))
        {
            spc.ReportDiagnostic(Diagnostic.Create(DuplicateFSLIDDescriptor, Location.None, guid, existing, memberAccess));
            return;
        }

        fslidOwners[guid] = memberAccess;
        allEntries.Add(new AllEntry(containerGlobalName, memberName, guid));
        if (type is not null)
            lcaTypes.Add(type);
    }

    private static List<string> BuildInitLines(
        SourceProductionContext spc, string scopeName, string memberName,
        int id, Dictionary<string, JsonValue> entry, SpellSchema schema)
    {
        var parts = new List<string> { "Id = " + id.ToString(CultureInfo.InvariantCulture) };

        foreach (var prop in schema.Scalars)
        {
            if (entry.TryGetValue(prop.JsonKey, out var v) && ScalarValue(prop, v) is { } value)
                parts.Add(prop.Name + " = " + value);
        }

        foreach (var key in entry.Keys)
        {
            if (!schema.KnownJsonKeys.Contains(key))
                spc.ReportDiagnostic(Diagnostic.Create(UnknownPropertyKeyDescriptor, Location.None, key, memberName, scopeName));
        }

        if (entry.TryGetValue("costs", out var costsValue) && costsValue.Object is { } costs)
        {
            var costParts = new List<string>();
            foreach (var costKey in costs.Keys)
            {
                if (costs[costKey].Number is not { } cv)
                    continue;
                if (schema.CostTokens.TryGetValue(costKey, out var memberAccess))
                    costParts.Add("[" + memberAccess + "] = " + ((int)Math.Round(cv)).ToString(CultureInfo.InvariantCulture));
                else
                    spc.ReportDiagnostic(Diagnostic.Create(UnknownCostKeyDescriptor, Location.None, costKey, memberName, scopeName));
            }
            if (costParts.Count > 0)
                parts.Add("Costs = new global::System.Collections.Generic.Dictionary<" +
                          schema.ResourceTypesGlobalName + ", int> { " + string.Join(", ", costParts) + " }");
        }

        if (schema.Generation is { } generation
            && entry.TryGetValue(GenerationKey, out var generationValue)
            && generationValue.Object is { } stated)
        {
            var generationParts = new List<string>();

            if (stated.TryGetValue("resource", out var resource) && resource.String is { } resourceToken
                && schema.CostTokens.TryGetValue(resourceToken, out var resourceAccess))
                generationParts.Add("Resource = " + resourceAccess);
            if (stated.TryGetValue("amount", out var amount) && amount.Number is { } amountValue)
                generationParts.Add("Amount = " + Fmt(amountValue));
            if (stated.TryGetValue("criticalAmount", out var critical) && critical.Number is { } criticalValue)
                generationParts.Add("CriticalAmount = " + Fmt(criticalValue));
            if (stated.TryGetValue("measure", out var measure) && measure.String is { } measureName
                && generation.Measures.Contains(measureName))
                generationParts.Add("Measure = " + generation.MeasureGlobalName + "." + measureName);
            if (stated.TryGetValue("trigger", out var trigger) && trigger.String is { } triggerName
                && generation.Triggers.Contains(triggerName))
                generationParts.Add("Trigger = " + generation.TriggerGlobalName + "." + triggerName);

            if (generationParts.Count > 0)
                parts.Add("ResourceGeneration = new " + generation.GlobalName +
                          " { " + string.Join(", ", generationParts) + " }");
        }

        return parts;
    }

    private static string? ScalarValue(ScalarProp prop, JsonValue v)
    {
        switch (prop.Kind)
        {
            case ScalarKind.String:
                return Literal(v.String ?? "");
            case ScalarKind.Int when v.Number is { } ni:
                return ((int)Math.Round(ni)).ToString(CultureInfo.InvariantCulture);
            case ScalarKind.Double when v.Number is { } nd:
                return Fmt(nd);
            case ScalarKind.Bool when v.Bool is { } nb:
                return nb ? "true" : "false";
            case ScalarKind.Enum when v.String is { } es && prop.EnumMembers is { } members && members.Contains(es):
                return prop.EnumGlobalName + "." + es;
            case ScalarKind.Record when v.Object is { } record && prop.RecordMembers is { } recordMembers:
                var assignments = new List<string>();
                foreach (var member in recordMembers)
                    if (record.TryGetValue(member.JsonKey, out var memberValue) && ScalarValue(member, memberValue) is { } value)
                        assignments.Add(member.Name + " = " + value);
                return "new " + prop.EnumGlobalName + " { " + string.Join(", ", assignments) + " }";
            default:
                return null;
        }
    }

    /// <summary>
    /// The settable scalar, enum and nested record properties of a record in the spells namespace, so a
    /// spell entry can state the record as a nested object. A record with a property of another shape is not one.
    /// </summary>
    private static bool TryClassifyRecord(ITypeSymbol type, out string recordGlobalName, out List<ScalarProp> members)
    {
        recordGlobalName = "";
        members = [];
        if (type.WithNullableAnnotation(NullableAnnotation.NotAnnotated) is not INamedTypeSymbol { TypeKind: TypeKind.Class } named
            || named.ContainingNamespace.ToDisplayString() != SpellsNamespace)
            return false;

        foreach (var member in named.GetMembers())
        {
            if (member is not IPropertySymbol p || p.SetMethod is null || p.IsStatic)
                continue;
            var key = CamelCase(p.Name);
            if (ClassifyScalar(p.Type) is { } kind)
                members.Add(new ScalarProp(p.Name, key, kind));
            else if (TryClassifyEnum(p.Type, out var enumGlobal, out var enumMembers))
                members.Add(new ScalarProp(p.Name, key, ScalarKind.Enum, enumGlobal, enumMembers));
            else if (TryClassifyRecord(p.Type, out var nestedGlobal, out var nestedMembers))
                members.Add(new ScalarProp(p.Name, key, ScalarKind.Record, nestedGlobal, RecordMembers: nestedMembers));
            else
                return false;
        }

        recordGlobalName = GlobalName(named);
        return members.Count > 0;
    }

    private static SpellSchema BuildSchema(Compilation compilation, ITypeSymbol? spellType)
    {
        var scalars = new List<ScalarProp>();
        var knownKeys = new HashSet<string>(StringComparer.Ordinal) { "id", "kind", "costs", GenerationKey };
        var costTokens = new Dictionary<string, string>(StringComparer.Ordinal);
        var resourceTypesGlobal = "global::FellowshipAnalyzer.Core.Game.ResourceTypes";

        if (spellType is not null)
        {
            foreach (var member in spellType.GetMembers())
            {
                if (member is not IPropertySymbol p || p.SetMethod is null)
                    continue;
                if (p.Name is "Id" or "Costs" or "ResourceGeneration")
                    continue;
                var key = CamelCase(p.Name);
                if (ClassifyScalar(p.Type) is { } kind)
                {
                    scalars.Add(new ScalarProp(p.Name, key, kind));
                    knownKeys.Add(key);
                }
                else if (TryClassifyEnum(p.Type, out var enumGlobal, out var enumMembers))
                {
                    scalars.Add(new ScalarProp(p.Name, key, ScalarKind.Enum, enumGlobal, enumMembers));
                    knownKeys.Add(key);
                }                else if (TryClassifyRecord(p.Type, out var recordGlobal, out var recordMembers))
                {
                    scalars.Add(new ScalarProp(p.Name, key, ScalarKind.Record, recordGlobal, RecordMembers: recordMembers));
                    knownKeys.Add(key);
                }

            }
        }

        var resourceTypes = compilation.GetTypeByMetadataName("FellowshipAnalyzer.Core.Game.ResourceTypes");
        if (resourceTypes is not null)
        {
            resourceTypesGlobal = GlobalName(resourceTypes);
            foreach (var member in resourceTypes.GetMembers())
                if (member is IFieldSymbol { IsConst: true } f)
                    costTokens[CamelCase(f.Name)] = resourceTypesGlobal + "." + f.Name;
        }

        return new SpellSchema(scalars, costTokens, knownKeys, resourceTypesGlobal, BuildGenerationSchema(compilation));
    }

    private static GenerationSchema? BuildGenerationSchema(Compilation compilation)
    {
        var generation = compilation.GetTypeByMetadataName(SpellsNamespace + ".ResourceGeneration");
        var measure = compilation.GetTypeByMetadataName(SpellsNamespace + ".GenerationMeasure");
        var trigger = compilation.GetTypeByMetadataName(SpellsNamespace + ".GenerationTrigger");
        if (generation is null || measure is null || trigger is null)
            return null;

        return new GenerationSchema(
            GlobalName(generation),
            GlobalName(measure), EnumMemberNames(measure),
            GlobalName(trigger), EnumMemberNames(trigger));
    }

    private static HashSet<string> EnumMemberNames(ITypeSymbol type)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in type.GetMembers())
            if (member is IFieldSymbol { IsConst: true } f)
                names.Add(f.Name);
        return names;
    }

    private static HashSet<string>? BuildHeroNameSet(Compilation compilation)
    {
        var heroName = compilation.GetTypeByMetadataName("FellowshipAnalyzer.Core.Analysis.HeroName");
        if (heroName is null)
            return null;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var member in heroName.GetMembers())
            if (member is IFieldSymbol { IsConst: true } f)
                set.Add(f.Name);
        return set;
    }

    private static ScalarKind? ClassifyScalar(ITypeSymbol type)
    {
        var t = type;
        if (t is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nt)
            t = nt.TypeArguments[0];
        return t.SpecialType switch
        {
            SpecialType.System_Int32 => ScalarKind.Int,
            SpecialType.System_Double => ScalarKind.Double,
            SpecialType.System_String => ScalarKind.String,
            SpecialType.System_Boolean => ScalarKind.Bool,
            _ => null,
        };
    }

    private static bool TryClassifyEnum(ITypeSymbol type, out string enumGlobalName, out HashSet<string> members)
    {
        enumGlobalName = "";
        members = new HashSet<string>(StringComparer.Ordinal);
        var t = type;
        if (t is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nt)
            t = nt.TypeArguments[0];
        if (t.TypeKind != TypeKind.Enum)
            return false;
        enumGlobalName = GlobalName(t);
        foreach (var member in t.GetMembers())
            if (member is IFieldSymbol { IsConst: true } f)
                members.Add(f.Name);
        return true;
    }

    private static string CamelCase(string name) =>
        name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);

    /// <summary>
    /// Turns the <c>talents</c> section (hero → member → entry) into one <c>Talents</c> class of static
    /// <c>Talent</c> members per hero, plus the companion <c>{Hero}Talents</c> id constants. Talents have
    /// their own class because a talent and an ability in the same hero scope often share a name, and they
    /// are not registry members, so they stay out of <c>Spells.All</c>.
    /// </summary>
    private static void EmitTalents(
        SourceProductionContext spc,
        Dictionary<string, JsonValue> heroes,
        KindInfo talentKind,
        SpellSchema schema,
        HashSet<string>? heroNames)
    {
        if (talentKind.Type is null)
            return;

        foreach (var heroKey in SortedKeys(heroes))
        {
            if (heroes[heroKey].Object is not { } heroObj)
                continue;

            if (!IsValidIdentifierSeed(heroKey))
            {
                spc.ReportDiagnostic(Diagnostic.Create(UnknownScopeDescriptor, Location.None, heroKey));
                continue;
            }

            var hero = Pascal(heroKey);
            if (heroNames is not null && !heroNames.Contains(hero))
                spc.ReportDiagnostic(Diagnostic.Create(ScopeNotHeroNameDescriptor, Location.None, heroKey));

            var scopeLabel = TalentsSection + "." + heroKey;
            var members = new List<EmitMember>();
            var constants = new List<TalentConstant>();

            foreach (var memberName in SortedKeys(heroObj))
            {
                if (heroObj[memberName].Object is not { } entry)
                    continue;

                if (!entry.TryGetValue("id", out var idValue) || idValue.Number is not { } idNum)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(MissingIdDescriptor, Location.None, memberName, scopeLabel));
                    continue;
                }

                var id = (int)Math.Round(idNum);
                int? uniqueTalentId = null;
                var talentEntry = entry;
                if (entry.TryGetValue(UniqueTalentIdKey, out var uniqueValue))
                {
                    talentEntry = new Dictionary<string, JsonValue>(entry, StringComparer.Ordinal);
                    talentEntry.Remove(UniqueTalentIdKey);
                    if (uniqueValue.Number is { } uniqueNum)
                        uniqueTalentId = (int)Math.Round(uniqueNum);
                }

                var loggedId = uniqueTalentId ?? id;
                var initLines = BuildInitLines(spc, scopeLabel, memberName, id, talentEntry, schema);
                if (uniqueTalentId is { } unique)
                    initLines.Add("UniqueTalentId = " + unique.ToString(CultureInfo.InvariantCulture));

                members.Add(new EmitMember(
                    talentKind.TypeName,
                    memberName,
                    talentKind.Offset + loggedId,
                    initLines));
                constants.Add(new TalentConstant(memberName, loggedId));
            }

            if (members.Count == 0)
                continue;

            EmitTalentClass(spc, hero, members);
            EmitTalentConstants(spc, hero, constants);
        }
    }

    private static void EmitTalentClass(SourceProductionContext spc, string hero, List<EmitMember> members)
    {
        var ns = SpellsNamespace + "." + hero;

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace " + ns + ";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>" + hero + "'s talent tree, generated from <c>data/spelldb.json</c>.</summary>");
        sb.AppendLine("public static partial class Talents");
        sb.AppendLine("{");
        foreach (var member in members)
        {
            var typeName = "global::" + SpellsNamespace + "." + member.TypeName;
            sb.AppendLine("    /// <summary>" + TalentSummary(hero, member) + "</summary>");
            sb.AppendLine("    public static " + typeName + " " + member.Name + " { get; } = new " +
                          typeName + " { " + string.Join(", ", member.InitLines) + " };");
            sb.AppendLine();
        }
        sb.AppendLine("}");

        spc.AddSource(HintName(ns, "Talents"), sb.ToString());
    }

    private static void EmitTalentConstants(SourceProductionContext spc, string hero, List<TalentConstant> constants)
    {
        var className = hero + "Talents";

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace " + SpellsNamespace + ";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// Compile-time native talent ids the combat log writes for <see cref=\"global::" + SpellsNamespace + "." + hero + ".Talents\"/>,");
        sb.AppendLine("/// generated so <c>[RequiresTalent(...)]</c> can reference talents as constants.");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static class " + className);
        sb.AppendLine("{");
        foreach (var constant in constants)
        {
            sb.AppendLine("    /// <summary>Native talent id the combat log writes for <c>" + constant.Name + "</c>.</summary>");
            sb.AppendLine("    public const int " + constant.Name + " = " +
                          constant.Id.ToString(CultureInfo.InvariantCulture) + ";");
        }
        sb.AppendLine("}");

        spc.AddSource(HintName(SpellsNamespace, className), sb.ToString());
    }

    private const string ItemTypeGlobalName = "global::FellowshipAnalyzer.Core.Common.Items.Item";

    private const string HeroNameGlobalName = "global::FellowshipAnalyzer.Core.Analysis.HeroName";

    /// <summary>
    /// Turns the <c>legendaries</c> section (hero → member → entry) into one <c>Legendaries</c> class of
    /// static <c>Item</c> members per hero, named for the power each item grants, plus the companion
    /// <c>{Hero}Legendaries</c> item id constants.
    /// </summary>
    private static void EmitLegendaries(
        SourceProductionContext spc,
        Dictionary<string, JsonValue> heroes,
        HashSet<string>? heroNames)
    {
        foreach (var heroKey in SortedKeys(heroes))
        {
            if (heroes[heroKey].Object is not { } heroObj)
                continue;

            if (!IsValidIdentifierSeed(heroKey))
            {
                spc.ReportDiagnostic(Diagnostic.Create(UnknownScopeDescriptor, Location.None, heroKey));
                continue;
            }

            var hero = Pascal(heroKey);
            if (heroNames is not null && !heroNames.Contains(hero))
                spc.ReportDiagnostic(Diagnostic.Create(ScopeNotHeroNameDescriptor, Location.None, heroKey));

            var scopeLabel = LegendariesSection + "." + heroKey;
            var entries = new List<LegendaryEntry>();

            foreach (var memberName in SortedKeys(heroObj))
            {
                if (heroObj[memberName].Object is not { } entry)
                    continue;

                if (!entry.TryGetValue("itemId", out var itemIdValue) || itemIdValue.Number is not { } itemId)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(MissingIdDescriptor, Location.None, memberName, scopeLabel));
                    continue;
                }

                var powerName = entry.TryGetValue("powerName", out var nameValue) ? nameValue.String ?? memberName : memberName;
                var itemName = entry.TryGetValue("itemName", out var itemNameValue) && itemNameValue.String is { Length: > 0 } ownName ? ownName : powerName;
                var icon = entry.TryGetValue("icon", out var iconValue) ? iconValue.String ?? "" : "";

                entries.Add(new LegendaryEntry(memberName, (int)Math.Round(itemId), itemName, powerName, icon));
            }

            if (entries.Count == 0)
                continue;

            EmitLegendaryClass(spc, hero, heroNames?.Contains(hero) == true ? HeroNameGlobalName + "." + hero : null, entries);
            EmitLegendaryConstants(spc, hero, entries);
        }
    }

    private static void EmitLegendaryClass(SourceProductionContext spc, string hero, string? heroMember, List<LegendaryEntry> entries)
    {
        var ns = SpellsNamespace + "." + hero;

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace " + ns + ";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>" + hero + "'s legendary items, generated from <c>data/spelldb.json</c>. Each member is named for the power its item grants and holds the item id.</summary>");
        sb.AppendLine("public partial class Legendaries : global::" + ItemsNamespace + ".IItemRegistry");
        sb.AppendLine("{");
        foreach (var entry in entries)
        {
            sb.AppendLine("    /// <summary>" + hero + "'s <c>" + entry.PowerName + "</c> legendary.</summary>");
            sb.AppendLine("    public static " + ItemTypeGlobalName + " " + entry.Member + " { get; } = new(" +
                          entry.ItemId.ToString(CultureInfo.InvariantCulture) + ", " +
                          Literal(entry.ItemName) + ", " + Literal(entry.Icon) +
                          (heroMember is null ? "" : ", " + heroMember) + ") { PowerName = " + Literal(entry.PowerName) + " };");
            sb.AppendLine();
        }
        sb.AppendLine("}");

        spc.AddSource(HintName(ns, "Legendaries"), sb.ToString());
    }

    private static void EmitLegendaryConstants(SourceProductionContext spc, string hero, List<LegendaryEntry> entries)
    {
        var className = hero + "Legendaries";

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace " + SpellsNamespace + ";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// Compile-time item ids for <see cref=\"global::" + SpellsNamespace + "." + hero + ".Legendaries\"/>,");
        sb.AppendLine("/// generated so an attribute can name a legendary as a constant.");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static class " + className);
        sb.AppendLine("{");
        foreach (var entry in entries)
        {
            sb.AppendLine("    /// <summary>Item id of <c>" + entry.Member + "</c>.</summary>");
            sb.AppendLine("    public const int " + entry.Member + " = " +
                          entry.ItemId.ToString(CultureInfo.InvariantCulture) + ";");
        }
        sb.AppendLine("}");

        spc.AddSource(HintName(SpellsNamespace, className), sb.ToString());
    }

    private static string TalentSummary(string hero, EmitMember member)
    {
        var display = DisplayName(member);
        return display.StartsWith("<c>", StringComparison.Ordinal)
            ? hero + "'s " + display + " talent."
            : hero + "'s <c>" + display + "</c> talent.";
    }

    private static void EmitRegistry(SourceProductionContext spc, RegistryModel registry)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace " + registry.Namespace + ";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>Spell definitions generated from <c>data/spelldb.json</c>.</summary>");
        sb.AppendLine("public partial class " + registry.ClassName + " : global::" + SpellsNamespace + ".ISpellRegistry");
        sb.AppendLine("{");
        AppendMembers(sb, registry.Members);
        sb.AppendLine("}");

        spc.AddSource(HintName(registry.Namespace, registry.ClassName), sb.ToString());
    }

    private static void EmitCentral(
        SourceProductionContext spc,
        string ns,
        string className,
        CentralTriggerInfo? central,
        List<EmitMember> sharedMembers,
        List<AllEntry> allEntries,
        string lcaGlobalName)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("using System.Collections.Frozen;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine();
        sb.AppendLine("namespace " + ns + ";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>Spell definitions shared by every hero, generated from <c>data/spelldb.json</c>.</summary>");
        sb.AppendLine("public static partial class " + className);
        sb.AppendLine("{");

        if (sharedMembers.Count > 0)
        {
            AppendMembers(sb, sharedMembers);
            sb.AppendLine();
        }

        sb.AppendLine("    /// <summary>All registered entries keyed by their <c>FSLID</c> value.</summary>");
        sb.AppendLine("    public static FrozenDictionary<int, " + lcaGlobalName + "> All { get; } =");
        sb.AppendLine("        new Dictionary<int, " + lcaGlobalName + ">");
        sb.AppendLine("        {");
        foreach (var entry in allEntries)
        {
            sb.AppendLine("            [" + entry.ContainerGlobalName + "." + entry.MemberName + ".FSLID.Value] = " +
                          entry.ContainerGlobalName + "." + entry.MemberName + ",");
        }
        sb.AppendLine("        }.ToFrozenDictionary();");
        sb.AppendLine("}");

        spc.AddSource(HintName(ns, className), sb.ToString());
    }

    private static void AppendMembers(StringBuilder sb, IEnumerable<EmitMember> members)
    {
        foreach (var member in members)
        {
            var typeName = "global::" + SpellsNamespace + "." + member.TypeName;
            sb.AppendLine("    /// <summary>" + DisplayName(member) + " (FSLID " +
                          member.FSLID.ToString(CultureInfo.InvariantCulture) + ").</summary>");
            sb.AppendLine("    [global::" + SpellsNamespace + ".SpellId(" +
                          member.FSLID.ToString(CultureInfo.InvariantCulture) + ")]");
            sb.AppendLine("    public static " + typeName + " " + member.Name + " { get; } = new " +
                          typeName + " { " + string.Join(", ", member.InitLines) + " };");
            sb.AppendLine();
        }
    }

    private static string DisplayName(EmitMember member)
    {
        foreach (var line in member.InitLines)
        {
            if (!line.StartsWith("Name = \"", StringComparison.Ordinal) || !line.EndsWith("\"", StringComparison.Ordinal))
                continue;
            var value = line.Substring("Name = \"".Length, line.Length - "Name = \"".Length - 1);
            if (value.Length == 0 || value.IndexOf('\\') >= 0)
                break;
            return XmlEscape(value);
        }
        return "<c>" + member.Name + "</c>";
    }

    private static string XmlEscape(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string HintName(string ns, string className) =>
        (string.IsNullOrEmpty(ns) ? className : ns.Replace('.', '_') + "_" + className) + ".Consolidated.g.cs";

    private static IEnumerable<string> SortedKeys(Dictionary<string, JsonValue> obj)
    {
        var keys = new List<string>(obj.Keys);
        keys.Sort(StringComparer.Ordinal);
        return keys;
    }

    private static bool IsValidIdentifierSeed(string scope)
    {
        if (scope.Length == 0)
            return false;
        if (!char.IsLetter(scope[0]) && scope[0] != '_')
            return false;
        foreach (var c in scope)
            if (!char.IsLetterOrDigit(c) && c != '_')
                return false;
        return true;
    }

    private static string Pascal(string scope) =>
        char.ToUpperInvariant(scope[0]) + scope.Substring(1);

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, true);

    private static string Fmt(double v) =>
        v == Math.Floor(v) && !double.IsInfinity(v)
            ? ((long)v).ToString(CultureInfo.InvariantCulture)
            : v.ToString("R", CultureInfo.InvariantCulture);

    private static ITypeSymbol? ResolveType(Compilation compilation, string globalTypeName)
    {
        var metadataName = globalTypeName.StartsWith("global::", StringComparison.Ordinal)
            ? globalTypeName.Substring("global::".Length)
            : globalTypeName;
        return compilation.GetTypeByMetadataName(metadataName);
    }

    private static ITypeSymbol? ComputeLcaType(List<ITypeSymbol> types)
    {
        ITypeSymbol? lca = null;
        foreach (var type in types)
            lca = lca is null ? type : ComputeLca(lca, type);
        return lca;
    }

    private static ITypeSymbol ComputeLca(ITypeSymbol a, ITypeSymbol b)
    {
        var ancestors = new HashSet<string>(StringComparer.Ordinal);
        var curr = a;
        while (curr != null)
        {
            ancestors.Add(curr.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
            curr = (curr as INamedTypeSymbol)?.BaseType;
        }

        curr = b;
        while (curr != null)
        {
            if (ancestors.Contains(curr.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)))
                return curr;
            curr = (curr as INamedTypeSymbol)?.BaseType;
        }

        return a;
    }

    private static bool TryComputeFslid(IPropertySymbol property, CancellationToken ct, out int fslid)
    {
        fslid = 0;
        if (!TryReadCtorInt(property, ct, out var id)) return false;
        fslid = RangeOffsetForType(property.Type) + id;
        return true;
    }

    private static int RangeOffsetForType(ITypeSymbol type)
    {
        var current = type;
        while (current is not null)
        {
            if (current.ContainingNamespace?.ToDisplayString() == SpellsNamespace)
            {
                switch (current.Name)
                {
                    case "Weapon": return 3_000_000;
                    case "Talent": return 2_000_000;
                    case "Effect": return 1_000_000;
                }
            }
            current = current.BaseType;
        }
        return 0;
    }

    private static bool TryReadCtorInt(IPropertySymbol property, CancellationToken ct, out int id)
    {
        id = 0;
        if (property.DeclaringSyntaxReferences.Length == 0) return false;
        if (property.DeclaringSyntaxReferences[0].GetSyntax(ct) is not PropertyDeclarationSyntax pds) return false;
        if (pds.Initializer is not { } initializer) return false;

        var initExpr = initializer.Value switch
        {
            ObjectCreationExpressionSyntax o => o.Initializer,
            ImplicitObjectCreationExpressionSyntax io => io.Initializer,
            _ => null,
        };
        if (initExpr is null) return false;
        foreach (var e in initExpr.Expressions)
            if (e is AssignmentExpressionSyntax { Left: IdentifierNameSyntax { Identifier.ValueText: "Id" } } a
                && a.Right is LiteralExpressionSyntax { Token.Value: int initId })
            { id = initId; return true; }
        return false;
    }

    private static bool HasFslidProperty(ITypeSymbol type)
    {
        var current = type;
        while (current != null)
        {
            foreach (var member in current.GetMembers("FSLID"))
                if (member is IPropertySymbol { GetMethod: not null })
                    return true;
            current = (current as INamedTypeSymbol)?.BaseType;
        }
        return false;
    }

    private static string GlobalName(ITypeSymbol type) =>
        type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static string NamespaceOf(INamedTypeSymbol type) =>
        type.ContainingNamespace?.IsGlobalNamespace == false
            ? type.ContainingNamespace.ToDisplayString()
            : string.Empty;

    private sealed class CentralTriggerInfo(string ClassName, string Namespace, ImmutableArray<CentralMember> Members)
    {
        public string ClassName { get; } = ClassName;
        public string Namespace { get; } = Namespace;
        public ImmutableArray<CentralMember> Members { get; } = Members;
    }

    private readonly struct CentralMember(string Name, string GlobalTypeName, int FSLID)
    {
        public string Name { get; } = Name;
        public string GlobalTypeName { get; } = GlobalTypeName;
        public int FSLID { get; } = FSLID;
    }

    private readonly struct KindInfo(string TypeName, int Offset, ITypeSymbol? Type)
    {
        public string TypeName { get; } = TypeName;
        public int Offset { get; } = Offset;
        public ITypeSymbol? Type { get; } = Type;
    }

    private readonly struct ScopeTarget(string Namespace, string ClassName, string GlobalName, bool IsCentral)
    {
        public string Namespace { get; } = Namespace;
        public string ClassName { get; } = ClassName;
        public string GlobalName { get; } = GlobalName;
        public bool IsCentral { get; } = IsCentral;
    }

    private sealed class RegistryModel(string Namespace, string ClassName, List<EmitMember> Members)
    {
        public string Namespace { get; } = Namespace;
        public string ClassName { get; } = ClassName;
        public List<EmitMember> Members { get; } = Members;
    }

    private readonly struct TalentConstant(string Name, int Id)
    {
        public string Name { get; } = Name;
        public int Id { get; } = Id;
    }

    private readonly struct LegendaryEntry(string Member, int ItemId, string ItemName, string PowerName, string Icon)
    {
        public string Member { get; } = Member;
        public int ItemId { get; } = ItemId;
        public string ItemName { get; } = ItemName;
        public string PowerName { get; } = PowerName;
        public string Icon { get; } = Icon;
    }

    private readonly struct EmitMember(string TypeName, string Name, int FSLID, List<string> InitLines)
    {
        public string TypeName { get; } = TypeName;
        public string Name { get; } = Name;
        public int FSLID { get; } = FSLID;
        public List<string> InitLines { get; } = InitLines;
    }

    private readonly struct AllEntry(string ContainerGlobalName, string MemberName, int FSLID)
    {
        public string ContainerGlobalName { get; } = ContainerGlobalName;
        public string MemberName { get; } = MemberName;
        public int FSLID { get; } = FSLID;
    }

    private enum ScalarKind { Int, Double, String, Bool, Enum, Record }

    private readonly struct ScalarProp(
        string Name, string JsonKey, ScalarKind Kind,
        string? EnumGlobalName = null, HashSet<string>? EnumMembers = null,
        List<ScalarProp>? RecordMembers = null)
    {
        public string Name { get; } = Name;
        public string JsonKey { get; } = JsonKey;
        public ScalarKind Kind { get; } = Kind;
        public string? EnumGlobalName { get; } = EnumGlobalName;
        public HashSet<string>? EnumMembers { get; } = EnumMembers;
        public List<ScalarProp>? RecordMembers { get; } = RecordMembers;
    }

    private sealed class SpellSchema(
        List<ScalarProp> Scalars,
        Dictionary<string, string> CostTokens,
        HashSet<string> KnownJsonKeys,
        string ResourceTypesGlobalName,
        GenerationSchema? Generation)
    {
        public List<ScalarProp> Scalars { get; } = Scalars;
        public Dictionary<string, string> CostTokens { get; } = CostTokens;
        public HashSet<string> KnownJsonKeys { get; } = KnownJsonKeys;
        public string ResourceTypesGlobalName { get; } = ResourceTypesGlobalName;
        public GenerationSchema? Generation { get; } = Generation;
    }

    private sealed class GenerationSchema(
        string GlobalName,
        string MeasureGlobalName,
        HashSet<string> Measures,
        string TriggerGlobalName,
        HashSet<string> Triggers)
    {
        public string GlobalName { get; } = GlobalName;
        public string MeasureGlobalName { get; } = MeasureGlobalName;
        public HashSet<string> Measures { get; } = Measures;
        public string TriggerGlobalName { get; } = TriggerGlobalName;
        public HashSet<string> Triggers { get; } = Triggers;
    }
}
