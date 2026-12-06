using FellowshipAnalyzer.Core.FellowshipLogs;

namespace FellowshipAnalyzer.Core.Analysis;

/// <summary>
/// Declarative metadata for a hero: how well-supported it is, who maintains it, which season its
/// analysis targets, an example report, and its changelog. Declared as a public static
/// <c>HeroConfig</c> member on the hero's parser and collected at compile time into the
/// <c>HeroManifest</c>; heroes that declare none resolve to <see cref="Unmaintained"/>.
/// </summary>
public sealed record HeroConfig
{
    /// <summary>How complete the hero's analysis is.</summary>
    public SupportLevel Support { get; init; } = SupportLevel.None;

    /// <summary>People responsible for the hero's analysis.</summary>
    public List<Contributor> Maintainers { get; init; } = [];

    /// <summary>
    /// The Fellowship Logs season the analysis supports. A dungeon from any other season is not analyzed for the
    /// hero.
    /// </summary>
    public Season? Season { get; init; }

    /// <summary>An example report path (<c>code/dungeonId/playerId</c>) demonstrating the hero.</summary>
    public string? ExampleReport { get; init; }

    /// <summary>The hero's changelog, most-recent-first when rendered.</summary>
    public List<ChangelogEntry> Changelog { get; init; } = [];

    /// <summary>The config a hero resolves to when it declares none.</summary>
    public static HeroConfig Unmaintained { get; } = new();
}
