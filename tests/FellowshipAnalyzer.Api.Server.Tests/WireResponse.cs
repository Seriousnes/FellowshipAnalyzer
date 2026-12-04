using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text.Json;

namespace FellowshipAnalyzer.Api.Server.Tests;

/// <summary>
/// One response as Kestrel framed it. Header presence is read from the unvalidated header collections before the
/// body is read, because <see cref="System.Net.Http.Headers.HttpContentHeaders.ContentLength"/> reports a computed
/// length for a buffered body that arrived without a <c>Content-Length</c> header.
/// </summary>
public sealed record WireResponse(
    HttpStatusCode Status,
    string? ContentLengthHeader,
    bool? TransferEncodingChunked,
    string? TransferEncodingHeader,
    string? ContentEncoding,
    IReadOnlyList<string> Vary,
    string? CacheStatus,
    string? CacheControl,
    string? AccessControlAllowOrigin,
    byte[] Body)
{
    public static async Task<WireResponse> GetAsync(HttpClient client, string url, string? acceptEncoding, string? origin = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (acceptEncoding is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Encoding", acceptEncoding);
        }
        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        var headers = response.Headers.NonValidated;
        var contentHeaders = response.Content.Headers.NonValidated;

        var contentLength = Joined(contentHeaders, "Content-Length");
        var transferEncoding = Joined(headers, "Transfer-Encoding") ?? Joined(contentHeaders, "Transfer-Encoding");
        var contentEncoding = Joined(contentHeaders, "Content-Encoding");
        var vary = (headers.TryGetValues("Vary", out var varyValues) ? varyValues : [])
            .SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .ToList();
        var cacheStatus = Joined(headers, "X-FellowshipAnalyzer-Cache");
        var cacheControl = Joined(headers, "Cache-Control");
        var allowOrigin = Joined(headers, "Access-Control-Allow-Origin");
        var chunked = response.Headers.TransferEncodingChunked;

        await using var stream = await response.Content.ReadAsStreamAsync();
        using var body = new MemoryStream();
        await stream.CopyToAsync(body);

        return new WireResponse(
            response.StatusCode,
            contentLength,
            chunked,
            transferEncoding,
            contentEncoding,
            vary,
            cacheStatus,
            cacheControl,
            allowOrigin,
            body.ToArray());
    }

    /// <summary>The <c>Content-Length</c> header as a number, or <c>null</c> when the response has none.</summary>
    public long? ContentLength =>
        ContentLengthHeader is not null && long.TryParse(ContentLengthHeader, NumberStyles.None, CultureInfo.InvariantCulture, out var length)
            ? length
            : null;

    public bool VaryIncludes(string header) => Vary.Contains(header, StringComparer.OrdinalIgnoreCase);

    public byte[] Gunzipped()
    {
        using var input = new GZipStream(new MemoryStream(Body), CompressionMode.Decompress);
        using var output = new MemoryStream();
        input.CopyTo(output);
        return output.ToArray();
    }

    public static IReadOnlyList<string> EventsOf(byte[] json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("events").EnumerateArray().Select(e => e.GetRawText()).ToList();
    }

    public static bool InProgressOf(byte[] json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("inProgress").GetBoolean();
    }

    public string Describe(string label) =>
        $"{label}: status={(int)Status} Content-Length={ContentLengthHeader ?? "(none)"} body={Body.Length} "
        + $"Transfer-Encoding={TransferEncodingHeader ?? "(none)"} chunked={TransferEncodingChunked?.ToString() ?? "(null)"} "
        + $"Content-Encoding={ContentEncoding ?? "(none)"} Vary=[{string.Join(", ", Vary)}] "
        + $"X-FellowshipAnalyzer-Cache={CacheStatus ?? "(none)"} Cache-Control={CacheControl ?? "(none)"} "
        + $"Access-Control-Allow-Origin={AccessControlAllowOrigin ?? "(none)"}";

    private static string? Joined(System.Net.Http.Headers.HttpHeadersNonValidated headers, string name) =>
        headers.TryGetValues(name, out var values) ? string.Join(", ", values) : null;
}
