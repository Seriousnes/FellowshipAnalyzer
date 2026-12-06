using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.FellowshipLogs;
using FellowshipAnalyzer.Core.UI.Components;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Shouldly;

using Xunit;

namespace FellowshipAnalyzer.Core.Tests.UI;

public sealed class HeroSupportCardTests
{
    [Theory]
    [InlineData(Season.HalloweenReset, "Accurate for Halloween Reset")]
    [InlineData(Season.EarlyAccessSeason3, "Accurate for Early Access Season 3")]
    public async Task Season_IsLabelledWithItsDescription(Season season, string expected)
    {
        var html = await RenderAsync(new HeroConfig { Support = SupportLevel.Minimal, Season = season });

        html.ShouldContain(expected);
    }

    [Fact]
    public async Task Season_IsHidden_ForAHeroWithNoSupport()
    {
        var html = await RenderAsync(new HeroConfig { Season = Season.HalloweenReset });

        html.ShouldNotContain("Accurate for");
    }

    private static async Task<string> RenderAsync(HeroConfig config)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(HeroSupportCard.Entry)] = new HeroConfigEntry(HeroName.Ardeos, config),
        });

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<HeroSupportCard>(parameters);
            return output.ToHtmlString();
        });
    }
}
