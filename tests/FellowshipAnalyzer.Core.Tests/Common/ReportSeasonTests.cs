using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.FellowshipLogs;
using Shouldly;
using Xunit;

namespace FellowshipAnalyzer.Core.Tests.Common;

public class ReportSeasonTests
{
    [Theory]
    [InlineData(25, Season.EarlyAccessSeason1)]
    [InlineData(50025, Season.EarlyAccessSeason2)]
    [InlineData(100025, Season.EarlyAccessSeason3)]
    [InlineData(29, Season.EarlyAccessSeason3)]
    [InlineData(150025, Season.HalloweenReset)]
    [InlineData(50029, Season.HalloweenReset)]
    [InlineData(36, Season.HalloweenReset)]
    [InlineData(200025, Season.WinterReset)]
    [InlineData(200036, Season.WinterReset)]
    [InlineData(200030, Season.WinterReset)]
    public void Season_IsTheSeasonWhoseDungeonsIncludeTheEncounter(int encounterId, Season expected)
    {
        Dungeon(1, encounterId).Season.ShouldBe(expected);
    }

    [Fact]
    public void Season_IsNull_ForAnEncounterInNoSeason()
    {
        Dungeon(1, 0).Season.ShouldBeNull();
    }

    [Fact]
    public void RequireSeason_Returns_ForADungeonFromTheHerosSeason()
    {
        Should.NotThrow(() => Dungeon(1, 150025).RequireSeason(HeroName.Ardeos, Season.HalloweenReset));
    }

    [Fact]
    public void RequireSeason_Returns_ForADungeonFromTheHerosEarlierSeason()
    {
        Should.NotThrow(() => Dungeon(1, 100011).RequireSeason(HeroName.Ardeos, Season.EarlyAccessSeason3));
    }

    [Fact]
    public void RequireSeason_Throws_ForADungeonFromAnotherSeason()
    {
        var dungeon = Dungeon(1, 100011);

        var exception = Should.Throw<DungeonSeasonException>(
            () => dungeon.RequireSeason(HeroName.Ardeos, Season.HalloweenReset));

        exception.Season.Dungeon.ShouldBe(dungeon);
        exception.Season.Hero.ShouldBe(HeroName.Ardeos);
        exception.Season.Supported.ShouldBe(Season.HalloweenReset);
        exception.Message.ShouldBe("Test is not from Halloween Reset.");
    }

    [Fact]
    public void RequireSeason_Throws_ForADungeonInNoSeason()
    {
        Should.Throw<DungeonSeasonException>(() => Dungeon(1, 0).RequireSeason(HeroName.Ardeos, Season.HalloweenReset));
    }

    [Fact]
    public void DungeonsFrom_AreTheSupportedSeasonsDungeonsInReportOrder()
    {
        var report = Report(
            Dungeon(1, 100011),
            Dungeon(2, 100025),
            Dungeon(3, 0),
            Dungeon(4, 29),
            Dungeon(5, 50031),
            Dungeon(6, 36),
            Dungeon(7, 150025));

        report.DungeonsFrom([Season.HalloweenReset]).Select(dungeon => dungeon.Id).ShouldBe([5, 6, 7]);
        report.DungeonsFrom([Season.EarlyAccessSeason3, Season.HalloweenReset])
            .Select(dungeon => dungeon.Id).ShouldBe([1, 2, 4, 5, 6, 7]);
    }

    private static ReportInfo Report(params ReportDungeon[] dungeons) =>
        new(
            Code: "abc",
            Title: "Test",
            StartTime: 0,
            EndTime: null,
            Dungeons: [.. dungeons],
            Actors: []);

    private static ReportDungeon Dungeon(int id, int encounterId) =>
        new(
            Id: id,
            Name: "Test",
            EncounterId: encounterId,
            Kill: true,
            StartTime: 0,
            EndTime: 0,
            Difficulty: null,
            FriendlyPlayers: null,
            CompletionPercentage: null);
}
