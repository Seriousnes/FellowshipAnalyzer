namespace FellowshipAnalyzer.Api.Core.Caching;

/// <summary>
/// Identifies a named partition in the persistent cache.
/// Each partition maps to a separate blob container in Azure Blob Storage.
/// </summary>
public enum CachePartition
{
    /// <summary>
    /// Report metadata - <see cref="FellowshipAnalyzer.Core.FellowshipLogs.AnalysisPreload"/>
    /// and <see cref="FellowshipAnalyzer.Core.FellowshipLogs.CharacterReports"/>.
    /// Maps to the <c>metadata</c> container (Hot tier).
    /// </summary>
    Metadata,

    /// <summary>
    /// Raw combat event JSON for completed dungeons (stored gzip-compressed).
    /// Maps to the <c>events</c> container (Cool tier).
    /// </summary>
    Events,
}
