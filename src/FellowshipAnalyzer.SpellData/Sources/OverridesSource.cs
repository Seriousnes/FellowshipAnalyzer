using System.Text.Json.Nodes;

namespace FellowshipAnalyzer.SpellData.Sources;

/// <summary>
/// Sparse per-spell override deltas, indexed by scope → member name. Each delta is a sparse
/// serialized <c>Spell</c> with only curator-set fields. The <c>talents</c> section holds talent deltas
/// by hero scope → talent member, apart from the spell scopes.
/// </summary>
public sealed class OverridesSource
{
    /// <summary>All spell override deltas, keyed first by scope then by member name.</summary>
    public Dictionary<string, Dictionary<string, JsonObject>> ByScopeAndMember { get; }

    /// <summary>All talent override deltas, keyed first by hero scope then by talent member name.</summary>
    public Dictionary<string, Dictionary<string, JsonObject>> TalentsByScopeAndMember { get; }

    private OverridesSource(
        Dictionary<string, Dictionary<string, JsonObject>> spells,
        Dictionary<string, Dictionary<string, JsonObject>> talents)
    {
        ByScopeAndMember = spells;
        TalentsByScopeAndMember = talents;
    }

    /// <summary>Loads overrides from <paramref name="path"/>, returning an empty source if the file does not exist.</summary>
    public static OverridesSource Load(string path)
    {
        if (!File.Exists(path))
            return new OverridesSource([], []);
        return Parse(JsonNode.Parse(File.ReadAllText(path))!.AsObject());
    }

    /// <summary>Parses an inline JSON string with the same scope→member→delta shape as the file.</summary>
    public static OverridesSource FromInline(string json) =>
        Parse(JsonNode.Parse(json)!.AsObject());

    private static OverridesSource Parse(JsonObject root)
    {
        var spells = new Dictionary<string, Dictionary<string, JsonObject>>();
        var talents = new Dictionary<string, Dictionary<string, JsonObject>>();
        foreach (var (scope, scopeNode) in root)
        {
            if (scopeNode is not JsonObject scopeObj)
                continue;

            if (scope == SpellDbWriter.TalentsSection)
            {
                foreach (var (hero, heroNode) in scopeObj)
                    if (heroNode is JsonObject heroObj)
                        talents[hero] = Members(heroObj);
                continue;
            }

            spells[scope] = Members(scopeObj);
        }
        return new OverridesSource(spells, talents);
    }

    private static Dictionary<string, JsonObject> Members(JsonObject scopeObj)
    {
        var members = new Dictionary<string, JsonObject>();
        foreach (var (member, memberNode) in scopeObj)
            if (memberNode is JsonObject delta)
                members[member] = (JsonObject)delta.DeepClone();
        return members;
    }
}
