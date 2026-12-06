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

public sealed class SeasonNoticeTests
{
    private const string HeroBody = "Fellowship Analyzer analyzes Ardeos in dungeons from Halloween Reset only.";

    [Fact]
    public async Task Title_NamesTheDungeonSeason_ForADungeonFromAnotherSeason()
    {
        var html = await RenderAsync(
            new DungeonSeason(Dungeon(100011), HeroName.Ardeos, Season.HalloweenReset), []);

        html.ShouldContain("Silent Dungeon is from Early Access Season 3");
        html.ShouldContain(HeroBody);
    }

    [Fact]
    public async Task Title_StatesNoSeason_ForADungeonInNoSeason()
    {
        var html = await RenderAsync(
            new DungeonSeason(Dungeon(0), HeroName.Ardeos, Season.HalloweenReset), []);

        html.ShouldContain("Silent Dungeon is in no Fellowship Logs season");
        html.ShouldContain(HeroBody);
    }

    [Fact]
    public async Task Title_StatesNoSupportedSeasonDungeon_WithoutADungeon()
    {
        var html = await RenderAsync(null, [Season.HalloweenReset]);

        html.ShouldContain("This report has no dungeon from Halloween Reset");
        html.ShouldContain("Fellowship Analyzer analyzes dungeons from Halloween Reset only.");
    }

    [Fact]
    public async Task Title_JoinsEverySupportedSeason_WithoutADungeon()
    {
        var html = await RenderAsync(null, [Season.EarlyAccessSeason3, Season.HalloweenReset]);

        html.ShouldContain("This report has no dungeon from Early Access Season 3 or Halloween Reset");
    }

    private static async Task<string> RenderAsync(DungeonSeason? dungeon, List<Season> supported)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(SeasonNotice.Dungeon)] = dungeon,
            [nameof(SeasonNotice.Supported)] = supported,
        });

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<SeasonNotice>(parameters);
            return output.ToHtmlString();
        });
    }

    private static ReportDungeon Dungeon(int encounterId) =>
        new(
            Id: 1,
            Name: "Silent Dungeon",
            EncounterId: encounterId,
            Kill: true,
            StartTime: 0,
            EndTime: 0,
            Difficulty: null,
            FriendlyPlayers: null,
            CompletionPercentage: null);
}
