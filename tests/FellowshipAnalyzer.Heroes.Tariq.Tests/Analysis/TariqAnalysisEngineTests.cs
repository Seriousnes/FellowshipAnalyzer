using FellowshipAnalyzer.Core;
using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.FellowshipLogs;
using FellowshipAnalyzer.Heroes.Tariq.Analysis;

using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using Xunit;

using TariqSpells = FellowshipAnalyzer.Core.Common.Spells.Tariq.Spells;

namespace FellowshipAnalyzer.Heroes.Tariq.Tests.Analysis;

public sealed class TariqAnalysisEngineTests
{
    [Fact]
    public async Task Analyze_ShouldProvideGuideComponentType()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreAnalysisServices();
        services.AddCoreAnalysis();
        services.AddTariqAnalysis();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var analyzer = scope.ServiceProvider.GetRequiredKeyedService<IHeroAnalyzer>(HeroName.Tariq);
        var result = await analyzer.Analyze([], playerId: 1, dungeon: new ReportDungeon(0, "", 0, null, 0, 0, null, null, null));

        result.GuideComponentType.ShouldNotBeNull();
    }

    [Fact]
    public async Task Analyze_SkullCrusherCastsOneSecondApart_ReadAsCastWithACharge()
    {
        var skullCrusher = TariqSpells.SkullCrusher.FSLID;
        var (parser, _) = await ThunderCallAnalyzerTests.AnalyzeAsync(
        [
            FuryEconomyAnalyzerTests.CastWithoutResources(1_000, skullCrusher),
            FuryEconomyAnalyzerTests.CastWithoutResources(2_000, skullCrusher),
        ]);

        var spellUsable = parser.GetModule<SpellUsable>().ShouldNotBeNull();

        spellUsable.Drifts.ShouldNotContain(drift => drift.SpellId == skullCrusher);
        spellUsable.IsAvailable(skullCrusher).ShouldBeTrue();
    }
}
