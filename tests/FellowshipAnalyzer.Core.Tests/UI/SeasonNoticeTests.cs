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
    private const string Body = "Fellowship Analyzer analyzes dungeons from Halloween Reset only.";

    private static readonly Season HalloweenReset = new(4, "Halloween Reset", Frozen: false, [150025]);

    private static readonly Season EarlyAccessSeason3 = new(3, "Early Access Season 3", Frozen: true, [100011]);

    [Fact]
    public async Task Title_NamesTheDungeonSeason_ForADungeonFromAnotherSeason()
    {
        var html = await RenderAsync(new DungeonSeason(Dungeon(100011), EarlyAccessSeason3, HalloweenReset));

        html.ShouldContain("Silent Dungeon is from Early Access Season 3");
        html.ShouldContain(Body);
    }

    [Fact]
    public async Task Title_StatesNoSeason_ForADungeonInNoSeason()
    {
        var html = await RenderAsync(new DungeonSeason(Dungeon(0), null, HalloweenReset));

        html.ShouldContain("Silent Dungeon is in no Fellowship Logs season");
        html.ShouldContain(Body);
    }

    [Fact]
    public async Task Title_StatesNoCurrentSeasonDungeon_WithoutADungeon()
    {
        var html = await RenderAsync(null);

        html.ShouldContain("This report has no dungeon from Halloween Reset");
        html.ShouldContain(Body);
    }

    private static async Task<string> RenderAsync(DungeonSeason? dungeon)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(SeasonNotice.Current)] = HalloweenReset,
            [nameof(SeasonNotice.Dungeon)] = dungeon,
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
