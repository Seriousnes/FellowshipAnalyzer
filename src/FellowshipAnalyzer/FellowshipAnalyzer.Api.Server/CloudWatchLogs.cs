using System.Diagnostics;
using System.Text;
using System.Text.Json;

using AWS.Logger;

using Microsoft.AspNetCore.Routing;

namespace FellowshipAnalyzer.Api.Server;

/// <summary>
/// Sends the API's logs to the CloudWatch Logs group that <c>CloudWatchLogs:LogGroup</c> names, one JSON object per
/// entry, so Logs Insights reads each message property as a field. The stack creates the group.
/// </summary>
public static class CloudWatchLogs
{
    /// <summary>Configuration section of the log group.</summary>
    public const string SectionName = "CloudWatchLogs";

    private const string RequestCategory = "FellowshipAnalyzer.Api.Server.Requests";
    private const string OriginalFormatKey = "{OriginalFormat}";
    private const string HealthPath = "/health";

    /// <summary>
    /// Adds the CloudWatch Logs provider when <c>CloudWatchLogs:LogGroup</c> names a group.
    /// </summary>
    public static WebApplicationBuilder AddCloudWatchLogs(this WebApplicationBuilder builder)
    {
        var logGroup = builder.Configuration[$"{SectionName}:LogGroup"];
        if (string.IsNullOrWhiteSpace(logGroup))
        {
            return builder;
        }

        builder.Logging.AddAWSProvider(new AWSLoggerConfig(logGroup) { DisableLogGroupCreation = true }, Format);
        return builder;
    }

    /// <summary>
    /// Logs each API request with its route template, status code and duration. Health checks are not logged.
    /// </summary>
    public static WebApplication UseRequestLog(this WebApplication app)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(RequestCategory);
        app.Use(async (context, next) =>
        {
            var started = Stopwatch.GetTimestamp();
            await next(context);
            if (context.Request.Path.StartsWithSegments(HealthPath))
            {
                return;
            }

            var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "unmatched";
            logger.LogInformation(
                "Request {Method} {Route} {StatusCode} {ElapsedMs}ms",
                context.Request.Method,
                route,
                context.Response.StatusCode,
                (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        });
        return app;
    }

    /// <summary>
    /// One log entry as a JSON object: <c>level</c>, <c>message</c>, <c>template</c>, each message property under
    /// its own name, and <c>exception</c> when there is one.
    /// </summary>
    public static string Format(LogLevel level, object? state, Exception? exception)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("level", level.ToString());
            json.WriteString("message", state?.ToString());
            if (state is IEnumerable<KeyValuePair<string, object?>> properties)
            {
                foreach (var (name, value) in properties)
                {
                    if (name == OriginalFormatKey)
                    {
                        json.WriteString("template", value?.ToString());
                        continue;
                    }

                    WriteValue(json, name, value);
                }
            }

            if (exception is not null)
            {
                json.WriteString("exception", exception.ToString());
            }

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private static void WriteValue(Utf8JsonWriter json, string name, object? value)
    {
        switch (value)
        {
            case null:
                json.WriteNull(name);
                break;
            case bool flag:
                json.WriteBoolean(name, flag);
                break;
            case int number:
                json.WriteNumber(name, number);
                break;
            case long number:
                json.WriteNumber(name, number);
                break;
            case double number:
                json.WriteNumber(name, number);
                break;
            default:
                json.WriteString(name, value.ToString());
                break;
        }
    }
}
