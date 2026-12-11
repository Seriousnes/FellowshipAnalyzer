namespace FellowshipAnalyzer.Core.FellowshipLogs;

/// <summary>The Fellowship Logs encounter ids of each <see cref="Season"/>'s dungeons.</summary>
public static class SeasonEncounters
{
    private static readonly Dictionary<Season, int[]> EncounterIds = new()
    {
        [Season.EarlyAccessSeason1] = [7, 23, 5, 13, 6, 11, 25, 15, 24, 12, 21, 8],
        [Season.EarlyAccessSeason2] = [50007, 50023, 50005, 50013, 50006, 50011, 50025, 50015, 50024, 50012, 50021, 50008],
        [Season.EarlyAccessSeason3] = [100007, 100023, 100005, 100013, 100006, 100011, 100025, 100015, 100024, 100012, 100021, 100008, 29, 31, 30],
        [Season.HalloweenReset] = [150007, 150013, 150006, 150025, 150024, 150012, 150021, 50029, 50031, 36, 50030],
        [Season.WinterReset] = [200023, 200007, 200005, 200008, 200012, 200015, 200006, 200021, 200011, 200025, 200024, 200036, 200031, 200030],
    };

    private static readonly Dictionary<int, Season> SeasonByEncounter =
        EncounterIds.SelectMany(entry => entry.Value.Select(id => KeyValuePair.Create(id, entry.Key))).ToDictionary();

    /// <summary>The season whose dungeons include <paramref name="encounterId"/>, or <see langword="null"/> when no season does.</summary>
    public static Season? Of(int encounterId) => SeasonByEncounter.TryGetValue(encounterId, out var season) ? season : null;
}
