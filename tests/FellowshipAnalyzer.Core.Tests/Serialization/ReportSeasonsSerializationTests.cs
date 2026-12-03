using System.Text.Json;
using System.Text.Json.Serialization;

using FellowshipAnalyzer.Core.FellowshipLogs;
using FellowshipAnalyzer.Core.Serialization;

using Shouldly;

using Xunit;

namespace FellowshipAnalyzer.Core.Tests.Serialization;

public sealed class ReportSeasonsSerializationTests
{
    private static readonly FellowshipAnalyzerJsonContext JsonContext = CreateClientJsonContext();

    private const string PreloadWithSeasonsJson = """
        {
          "reportInfo": {
            "code": "nZXxM2qVWJv8taPA",
            "title": "Test",
            "startTime": 0,
            "endTime": 1000,
            "dungeons": [],
            "actors": [],
            "seasons": {
              "all": [
                { "id": 3, "name": "Early Access Season 3", "frozen": true, "encounterIds": [100011, 29] },
                { "id": 4, "name": "Halloween Reset", "frozen": false, "encounterIds": [150025, 36] }
              ]
            }
          },
          "masterData": { "abilities": [], "actors": [] }
        }
        """;

    private const string PreloadWithoutSeasonsJson = """
        {
          "reportInfo": {
            "code": "nZXxM2qVWJv8taPA",
            "title": "Test",
            "startTime": 0,
            "endTime": 1000,
            "dungeons": [],
            "actors": []
          },
          "masterData": { "abilities": [], "actors": [] }
        }
        """;

    private static FellowshipAnalyzerJsonContext CreateClientJsonContext()
    {
        var options = new JsonSerializerOptions(JsonSerializerOptions.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            AllowOutOfOrderMetadataProperties = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: true));
        return new FellowshipAnalyzerJsonContext(new JsonSerializerOptions(options));
    }

    [Fact]
    public void Deserialize_ReadsTheSeasons()
    {
        var preload = JsonSerializer.Deserialize(PreloadWithSeasonsJson, JsonContext.AnalysisPreload)!;

        var current = preload.ReportInfo.Seasons.ShouldNotBeNull().Current.ShouldNotBeNull();
        current.Id.ShouldBe(4);
        current.Name.ShouldBe("Halloween Reset");
        current.EncounterIds.ShouldBe([150025, 36]);
    }

    [Fact]
    public void Deserialize_LeavesSeasonsNull_WhenTheResponseHasNone()
    {
        var preload = JsonSerializer.Deserialize(PreloadWithoutSeasonsJson, JsonContext.AnalysisPreload)!;

        preload.ReportInfo.Seasons.ShouldBeNull();
    }

    [Fact]
    public void Serialize_WritesSeasonsWithoutTheComputedSeason()
    {
        var preload = JsonSerializer.Deserialize(PreloadWithSeasonsJson, JsonContext.AnalysisPreload)!;

        var json = JsonSerializer.Serialize(preload, JsonContext.AnalysisPreload);

        json.ShouldContain("\"seasons\"");
        json.ShouldNotContain("\"current\"");
        json.ShouldNotContain("\"currentSeason\"");
    }
}
