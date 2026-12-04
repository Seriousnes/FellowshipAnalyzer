using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Tests.Analysis;
using FellowshipAnalyzer.Core.UI.Guides;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Shouldly;

using Xunit;

using XavianSpells = FellowshipAnalyzer.Core.Common.Spells.Xavian.Spells;

namespace FellowshipAnalyzer.Core.Tests.UI;

public sealed class InterruptGuideActivationTests
{
    [Fact]
    public async Task InterruptGuideIsInactiveWithNoInterruptCast()
    {
        var parser = await InterruptAnalyzerTests.AnalyzeAsync(
            InterruptAnalyzerTests.Cast(150, XavianSpells.BrilliantFlash));

        var html = await RenderAsync(parser);

        html.ShouldContain("section inactive");
        html.ShouldNotContain("Spells Interrupted");
    }

    [Fact]
    public async Task InterruptGuideIsActiveWithAnInterruptCast()
    {
        var parser = await InterruptAnalyzerTests.AnalyzeAsync(
            InterruptAnalyzerTests.Cast(150, XavianSpells.Interrupt));

        var html = await RenderAsync(parser);

        html.ShouldNotContain("section inactive");
        html.ShouldContain("Spells Interrupted");
    }

    private static async Task<string> RenderAsync(CombatLogParser parser)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        RenderFragment guide = builder =>
        {
            builder.OpenComponent<InterruptGuide>(0);
            builder.CloseComponent();
        };

        RenderFragment section = builder =>
        {
            builder.OpenComponent<Section>(0);
            builder.AddComponentParameter(1, nameof(Section.Title), "Utility");
            builder.AddComponentParameter(2, nameof(Section.ChildContent), guide);
            builder.CloseComponent();
        };

        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(CascadingValue<IHeroAnalyzer>.Value)] = parser,
            [nameof(CascadingValue<IHeroAnalyzer>.ChildContent)] = section,
        });

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<CascadingValue<IHeroAnalyzer>>(parameters);
            return output.ToHtmlString();
        });
    }
}
