using FellowshipAnalyzer.Core.FellowshipLogs;
using Shouldly;
using Xunit;

namespace FellowshipAnalyzer.Core.Tests.Common;

public class ReportSeasonTests
{
    private const string NoSeasonsMessage =
        "Fellowship Logs returned no seasons, so the season of this report's dungeons is unknown. Reload the page to try again.";

    private const string NoCurrentSeasonMessage =
        "Fellowship Logs has no current season, so no dungeon can be loaded.";

    private static readonly Season HalloweenReset = new(
        4,
        "Halloween Reset",
        Frozen: false,
        [150007, 150013, 150006, 150025, 150024, 150012, 150021, 50029, 50031, 36, 50030]);

    private static readonly Season EarlyAccessSeason3 = new(
        3,
        "Early Access Season 3",
        Frozen: true,
        [100007, 100023, 100005, 100013, 100006, 100011, 100025, 100015, 100024, 100012, 100021, 100008, 29, 31, 30]);

    private static readonly SeasonList Seasons = new([EarlyAccessSeason3, HalloweenReset]);

    [Fact]
    public void RequireCurrentSeason_Returns_ForACurrentSeasonDungeon()
    {
        var dungeon = Dungeon(1, 150025);
        var report = Report(Seasons, dungeon);

        Should.NotThrow(() => report.RequireCurrentSeason(dungeon));
        report.SeasonOf(dungeon).IsCurrent.ShouldBeTrue();
    }

    [Fact]
    public void RequireCurrentSeason_Throws_ForADungeonFromAnEarlierSeason()
    {
        var dungeon = Dungeon(1, 100011);
        var report = Report(Seasons, dungeon);

        var exception = Should.Throw<DungeonSeasonException>(() => report.RequireCurrentSeason(dungeon));

        exception.Season.Season.ShouldNotBeNull().Name.ShouldBe("Early Access Season 3");
        exception.Season.Current.Name.ShouldBe("Halloween Reset");
    }

    [Fact]
    public void RequireCurrentSeason_Throws_ForADungeonInNoSeason()
    {
        var dungeon = Dungeon(1, 0);
        var report = Report(Seasons, dungeon);

        var exception = Should.Throw<DungeonSeasonException>(() => report.RequireCurrentSeason(dungeon));

        exception.Season.Season.ShouldBeNull();
    }

    [Fact]
    public void CurrentSeasonDungeons_AreTheCurrentSeasonDungeonsInReportOrder()
    {
        var report = Report(
            Seasons,
            Dungeon(1, 100011),
            Dungeon(2, 100025),
            Dungeon(3, 0),
            Dungeon(4, 29),
            Dungeon(5, 50031),
            Dungeon(6, 36),
            Dungeon(7, 150025));

        report.CurrentSeasonDungeons().Select(dungeon => dungeon.Id).ShouldBe([5, 6, 7]);
    }

    [Fact]
    public void SeasonMembers_Throw_WhenTheReportHasNoSeasons()
    {
        var dungeon = Dungeon(1, 150025);
        var report = Report(null, dungeon);

        Should.Throw<InvalidOperationException>(() => report.CurrentSeason).Message.ShouldBe(NoSeasonsMessage);
        Should.Throw<InvalidOperationException>(() => report.CurrentSeasonDungeons()).Message.ShouldBe(NoSeasonsMessage);
        Should.Throw<InvalidOperationException>(() => report.RequireCurrentSeason(dungeon)).Message.ShouldBe(NoSeasonsMessage);
    }

    [Fact]
    public void SeasonMembers_Throw_WhenEverySeasonIsFrozen()
    {
        var dungeon = Dungeon(1, 150025);
        var report = Report(new SeasonList([EarlyAccessSeason3, HalloweenReset with { Frozen = true }]), dungeon);

        Should.Throw<InvalidOperationException>(() => report.CurrentSeason).Message.ShouldBe(NoCurrentSeasonMessage);
        Should.Throw<InvalidOperationException>(() => report.CurrentSeasonDungeons()).Message.ShouldBe(NoCurrentSeasonMessage);
        Should.Throw<InvalidOperationException>(() => report.RequireCurrentSeason(dungeon)).Message.ShouldBe(NoCurrentSeasonMessage);
    }

    [Fact]
    public void Current_IsTheUnfrozenSeasonWithTheHigherId()
    {
        var seasons = new SeasonList([HalloweenReset, EarlyAccessSeason3 with { Frozen = false }]);

        seasons.Current.ShouldBe(HalloweenReset);
    }

    [Fact]
    public void Of_IsTheCurrentSeason_ForAnEncounterAlsoInAFrozenSeason()
    {
        var shared = HalloweenReset with { EncounterIds = [.. HalloweenReset.EncounterIds, 100011] };
        var seasons = new SeasonList([EarlyAccessSeason3, shared]);

        seasons.Of(Dungeon(1, 100011)).ShouldBe(shared);
    }

    private static ReportInfo Report(SeasonList? seasons, params ReportDungeon[] dungeons) =>
        new(
            Code: "abc",
            Title: "Test",
            StartTime: 0,
            EndTime: null,
            Dungeons: [.. dungeons],
            Actors: [],
            Seasons: seasons);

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
