using Amazon.S3;

using FellowshipAnalyzer.Api.Core;
using FellowshipAnalyzer.Api.Core.Caching;
using FellowshipAnalyzer.Api.Core.Generated;
using FellowshipAnalyzer.Api.Server;

var builder = WebApplication.CreateBuilder(args);

builder.AddApiDefaults();
builder.AddCloudWatchLogs();

builder.Services.AddFellowshipLogsApi(
    builder.Configuration,
    allowDevelopmentLoopbackOrigins: builder.Environment.IsDevelopment());

var cacheOptions = builder.Configuration.GetSection(S3PersistentCacheOptions.SectionName).Get<S3PersistentCacheOptions>()
    ?? new S3PersistentCacheOptions();
if (string.IsNullOrWhiteSpace(cacheOptions.Bucket))
{
    throw new InvalidOperationException($"{S3PersistentCacheOptions.SectionName}:Bucket names no bucket.");
}
builder.Services.AddSingleton(cacheOptions);
builder.Services.AddSingleton<IAmazonS3>(_ => new AmazonS3Client());
builder.Services.AddSingleton<IPersistentCache, S3PersistentCache>();

var app = builder.Build();

app.UseRequestLog();

app.MapHealthChecks("/health");
app.MapFellowshipApiEndpoints();

app.Run();
