using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace FellowshipAnalyzer.Api.Server.Tests;

/// <summary>
/// Fellowship Logs token endpoint and GraphQL endpoint on one handler. Every events and deaths
/// query is answered with one page. A report code starting with <see cref="InProgressPrefix"/>
/// is an in-progress dungeon.
/// </summary>
public sealed class FakeUpstream
{
    public const string InProgressPrefix = "live-";
    public const string TokenPath = "/oauth/token";
    private const int PlayerId = 1;
    private const double DungeonEndTime = 10_000;

    public IReadOnlyList<string> Events { get; } = Enumerable.Range(1, 6).Select(i => Event(1000 + (i * 250), i)).ToList();

    public IReadOnlyList<string> EnemyDeaths { get; } = Enumerable.Range(0, 3).Select(i => Event(1500 + (i * 400), 1000 + i)).ToList();

    public IReadOnlyList<string> FriendlyDeaths { get; } = Enumerable.Range(0, 2).Select(i => Event(1700 + (i * 600), 2000 + i)).ToList();

    public IReadOnlyList<string> Deaths => EnemyDeaths.Concat(FriendlyDeaths).ToList();

    /// <summary>A new handler over this upstream, for one <see cref="IHttpClientFactory"/> handler pipeline.</summary>
    public HttpMessageHandler CreateHandler() => new Handler(this);

    private async Task<HttpResponseMessage> AnswerAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.AbsolutePath.EndsWith(TokenPath, StringComparison.Ordinal))
        {
            return Json("""{"access_token":"test","expires_in":3600}""");
        }

        using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        var root = document.RootElement;
        var operation = root.TryGetProperty("operationName", out var name) && name.GetString() is { } named
            ? named
            : root.GetProperty("query").GetString()!.Split(['(', '{', ' '], StringSplitOptions.RemoveEmptyEntries)[1];
        var variables = root.GetProperty("variables");
        var inProgress = variables.GetProperty("code").GetString()!.StartsWith(InProgressPrefix, StringComparison.Ordinal);

        var report = operation switch
        {
            "GetUsageFacts" => """{"__typename":"Report","fights":[],"masterData":null}""",
            "GetEvents" => EventsReport(variables, inProgress),
            "GetDeaths" => DeathsReport(variables, inProgress),
            _ => throw new InvalidOperationException($"Unexpected operation {operation}."),
        };

        return Json("""{"data":{"reportData":{"__typename":"ReportData","report":""" + report + "}}}");
    }

    private string EventsReport(JsonElement variables, bool inProgress)
    {
        var report = new StringBuilder("""{"__typename":"Report",""");
        AppendDungeon(report, variables, inProgress);
        report.Append("\"events\":");
        AppendPage(report, Events);
        report.Append('}');
        return report.ToString();
    }

    private string DeathsReport(JsonElement variables, bool inProgress)
    {
        var report = new StringBuilder("""{"__typename":"Report",""");
        AppendDungeon(report, variables, inProgress);
        if (variables.GetProperty("includeEnemyDeaths").GetBoolean())
        {
            report.Append("\"enemyDeaths\":");
            AppendPage(report, EnemyDeaths);
            report.Append(',');
        }
        if (variables.GetProperty("includeFriendlyDeaths").GetBoolean())
        {
            report.Append("\"friendlyDeaths\":");
            AppendPage(report, FriendlyDeaths);
            report.Append(',');
        }
        report.Length--;
        report.Append('}');
        return report.ToString();
    }

    private static void AppendDungeon(StringBuilder report, JsonElement variables, bool inProgress)
    {
        if (variables.GetProperty("includeDungeon").GetBoolean())
        {
            report.Append($$"""
                "fights":[{"__typename":"ReportFight","inProgress":{{(inProgress ? "true" : "false")}},"endTime":{{Format(DungeonEndTime)}}}],
                """);
        }
    }

    private static void AppendPage(StringBuilder report, IReadOnlyList<string> events)
    {
        report.Append("""{"__typename":"ReportEventPaginator","data":[""");
        report.AppendJoin(',', events);
        report.Append("""],"nextPageTimestamp":null}""");
    }

    private static string Event(double timestamp, int id) =>
        $$"""{"timestamp":{{Format(timestamp)}},"type":"cast","sourceID":{{PlayerId}},"id":{{id}}}""";

    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class Handler(FakeUpstream upstream) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            upstream.AnswerAsync(request, cancellationToken);
    }
}
