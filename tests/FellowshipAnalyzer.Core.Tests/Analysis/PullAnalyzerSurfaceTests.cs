using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Core.FellowshipLogs;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace FellowshipAnalyzer.Core.Tests.Analysis;

/// <summary>
/// The M3 placeholder re-expressed through the M4 attribute surface (<c>[AddState]</c> /
/// <c>[AddAnalyzer]</c> / <c>[ForPull]</c>), proving the generator emits a working per-pull
/// pipeline and the three typed read paths.
/// </summary>
public sealed class PullAnalyzerSurfaceTests
{
    [Fact]
    public async Task GeneratedSurface_ProducesPerPullResults_AcrossAllReadPaths()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreAnalysisServices();
        services.AddCoreAnalysis();
        services.AddPullSurfaceAnalysis();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var parser = scope.ServiceProvider.GetRequiredService<PullSurfaceCombatLogParser>();

        var pulls = new List<DungeonPull>
        {
            new(Id: 1, EncounterId: 0, Kill: null, StartTime: 100, EndTime: 300, Name: "P0", EnemyNpcs: null),
            new(Id: 2, EncounterId: 42, Kill: true, StartTime: 500, EndTime: 700, Name: "P1", EnemyNpcs: null),
        };
        var events = new List<Event>
        {
            Buff(150), Buff(250),
            Buff(400),
            Buff(550), Buff(600), Buff(650),
        };

        await parser.Analyze(events, playerId: 7, dungeon: Dungeon(pulls));

        Assert.Equal(2, parser.PullBuffAnalyzers.Count);
        var (pull0, a0) = (parser.PullBuffAnalyzers[0].Pull, parser.PullBuffAnalyzers[0].Analyzer);
        var (pull1, a1) = (parser.PullBuffAnalyzers[1].Pull, parser.PullBuffAnalyzers[1].Analyzer);
        Assert.Equal(0, pull0.Index);
        Assert.Equal(1, pull1.Index);
        Assert.Equal(2, a0.PullCount);
        Assert.Equal(3, a1.PullCount);
        Assert.Equal(2, a0.DungeonCountAtEnd);
        Assert.Equal(6, a1.DungeonCountAtEnd);

        Assert.Same(a0, pull0.PullBuffAnalyzer);
        Assert.Same(a1, pull1.PullBuffAnalyzer);

        Assert.Same(a0, parser.For(pull0).PullBuffAnalyzer);
        Assert.Same(a1, parser.For(pull1).PullBuffAnalyzer);

        Assert.Equal(2, BuffEntries(parser).Count);
    }

    [Fact]
    public async Task SelectedPull_ClampsGeneratedSurfaceStream_AndLeavesPullsUnclamped()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreAnalysisServices();
        services.AddCoreAnalysis();
        services.AddPullSurfaceAnalysis();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var parser = scope.ServiceProvider.GetRequiredService<PullSurfaceCombatLogParser>();

        var pulls = new List<DungeonPull>
        {
            new(Id: 1, EncounterId: 0, Kill: null, StartTime: 100, EndTime: 300, Name: "P0", EnemyNpcs: null),
            new(Id: 2, EncounterId: 42, Kill: true, StartTime: 500, EndTime: 700, Name: "P1", EnemyNpcs: null),
        };
        var events = new List<Event>
        {
            Buff(150), Buff(250),
            Buff(550), Buff(600), Buff(650),
        };

        await parser.Analyze(events, playerId: 7, dungeon: Dungeon(pulls));

        Assert.Null(parser.SelectedPull);
        Assert.Equal(2, parser.PullBuffAnalyzers.Count);
        Assert.Equal(2, BuffEntries(parser).Count);

        var second = parser.Pulls[1];
        parser.SelectedPull = second;

        var clamped = parser.PullBuffAnalyzers;
        Assert.Single(clamped);
        Assert.Same(second, clamped[0].Pull);
        Assert.Single(BuffEntries(parser));
        Assert.All(parser.PullAnalyzers, entry => Assert.Same(second, entry.Pull));

        Assert.Equal(2, parser.Pulls.Count);

        parser.SelectedPull = null;
        Assert.Equal(2, parser.PullBuffAnalyzers.Count);
        Assert.Equal(2, BuffEntries(parser).Count);
    }

    private static List<(PullStartEvent Pull, Analyzer Analyzer)> BuffEntries(CombatLogParser parser) =>
        [.. parser.PullAnalyzers.Where(entry => entry.Analyzer is PullBuffAnalyzer)];

    [Fact]
    public async Task EachAnalysis_ResolvesItsOwnParser_SoOneReportsSurfacesNeverShowAnothers()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreAnalysisServices();
        services.AddCoreAnalysis();
        services.AddPullSurfaceAnalysis();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var first = scope.ServiceProvider.GetRequiredService<PullSurfaceCombatLogParser>();
        var second = scope.ServiceProvider.GetRequiredService<PullSurfaceCombatLogParser>();
        Assert.NotSame(first, second);

        var firstDungeon = Dungeon([
            new(Id: 1, EncounterId: 0, Kill: null, StartTime: 100, EndTime: 300, Name: "Trash", EnemyNpcs: null),
        ]);
        var secondDungeon = Dungeon([
            new(Id: 2, EncounterId: 42, Kill: true, StartTime: 100, EndTime: 300, Name: "Boss", EnemyNpcs: null),
            new(Id: 3, EncounterId: 43, Kill: true, StartTime: 500, EndTime: 700, Name: "Boss Two", EnemyNpcs: null),
        ]);

        await first.Analyze([Buff(150)], playerId: 7, dungeon: firstDungeon);
        await second.Analyze([Buff(150), Buff(550)], playerId: 7, dungeon: secondDungeon);

        Assert.Equal(["Trash"], first.PullBuffAnalyzers.Select(entry => entry.Pull.Name));
        Assert.Equal(["Boss", "Boss Two"], second.PullBuffAnalyzers.Select(entry => entry.Pull.Name));
    }

    [Fact]
    public async Task SelectedPull_OnSkippedKind_ReturnsEmptySurface()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreAnalysisServices();
        services.AddCoreAnalysis();
        services.AddPullClampAnalysis();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var parser = scope.ServiceProvider.GetRequiredService<PullClampCombatLogParser>();

        var pulls = new List<DungeonPull>
        {
            new(Id: 1, EncounterId: 0, Kill: null, StartTime: 100, EndTime: 300, Name: "Trash", EnemyNpcs: null),
            new(Id: 2, EncounterId: 42, Kill: true, StartTime: 500, EndTime: 700, Name: "Boss", EnemyNpcs: null),
        };
        var events = new List<Event>
        {
            Buff(150),
            Buff(550), Buff(600),
        };

        await parser.Analyze(events, playerId: 7, dungeon: Dungeon(pulls));

        Assert.Single(parser.SingleOnlyAnalyzers);
        var bossPull = parser.SingleOnlyAnalyzers[0].Pull;
        Assert.True(bossPull.IsBoss);

        var trashPull = parser.Pulls[0];
        Assert.False(trashPull.IsBoss);

        parser.SelectedPull = trashPull;
        Assert.Empty(parser.SingleOnlyAnalyzers);

        parser.SelectedPull = bossPull;
        Assert.Single(parser.SingleOnlyAnalyzers);
        Assert.Same(bossPull, parser.SingleOnlyAnalyzers[0].Pull);
    }

    private static ReportDungeon Dungeon(List<DungeonPull> pulls)
        => new(Id: 0, Name: "Dungeon", EncounterId: 0, Kill: null,
            StartTime: 0, EndTime: 1000, Difficulty: null,
            FriendlyPlayers: null, CompletionPercentage: null, InProgress: false,
            DungeonPulls: pulls);

    private static ApplyBuffEvent Buff(int timestamp)
        => new() { Timestamp = timestamp, SourceId = 7, TargetId = 7 };
}

[AddAnalyzer<DungeonBuffCounter>]
[AddAnalyzer<PullBuffAnalyzer>]
public sealed partial class PullSurfaceCombatLogParser : CombatLogParser { }

public sealed partial class DungeonBuffCounter : Analyzer
{
    public int Count { get; private set; }

    [On<ApplyBuffEvent>(By = Actor.Player)]
    private void OnBuff(ApplyBuffEvent e) => Count++;
}

[ForPull(PullKind.Single | PullKind.Multi)]
public sealed partial class PullBuffAnalyzer(Lazy<DungeonBuffCounter> state) : Analyzer
{
    public int PullCount { get; private set; }
    public int DungeonCountAtEnd { get; private set; }

    [On<ApplyBuffEvent>(By = Actor.Player)]
    private void OnBuff(ApplyBuffEvent e) => PullCount++;

    [On<PullEndEvent>]
    private void OnPullEnd(PullEndEvent _) => DungeonCountAtEnd = state.Value.Count;
}

[AddAnalyzer<SingleOnlyAnalyzer>]
public sealed partial class PullClampCombatLogParser : CombatLogParser { }

[ForPull(PullKind.Single)]
public sealed partial class SingleOnlyAnalyzer : Analyzer
{
    public int PullCount { get; private set; }

    [On<ApplyBuffEvent>(By = Actor.Player)]
    private void OnBuff(ApplyBuffEvent e) => PullCount++;
}
