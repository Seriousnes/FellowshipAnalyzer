using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;

using Amazon.S3;
using Amazon.S3.Model;

using FellowshipAnalyzer.Api.Core.Caching;

namespace FellowshipAnalyzer.Api.Server;

/// <summary>
/// Amazon S3 <see cref="IPersistentCache"/>. Each partition is a key prefix in one bucket, named as
/// <see cref="BlobPersistentCacheOptions"/> names its container. An entry's expiry is the
/// <c>expiresAt</c> object metadata, checked on read; an expired entry is deleted lazily.
/// </summary>
public sealed class S3PersistentCache(IAmazonS3 s3, S3PersistentCacheOptions options, ILogger<S3PersistentCache> logger) : IPersistentCache
{
    private const string ExpiresAtMetadataKey = "expiresat";
    private const string UserMetadataPrefix = "x-amz-meta-";

    /// <inheritdoc />
    public async ValueTask<PersistentCacheEntry?> GetAsync(CachePartition partition, string key, CancellationToken ct)
    {
        GetObjectResponse response;
        try
        {
            response = await s3.GetObjectAsync(options.Bucket, ObjectKey(partition, key), ct);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            logger.LogInformation("S3 GET partition={Partition} key={Key} miss", partition, key);
            return null;
        }

        var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in response.Metadata.Keys)
        {
            var bare = name.StartsWith(UserMetadataPrefix, StringComparison.OrdinalIgnoreCase) ? name[UserMetadataPrefix.Length..] : name;
            metadata[bare] = response.Metadata[name];
        }

        DateTimeOffset? expiresAt = metadata.Remove(ExpiresAtMetadataKey, out var stored)
            && DateTimeOffset.TryParseExact(stored, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed
                : null;

        if (expiresAt is { } expiry && DateTimeOffset.UtcNow >= expiry)
        {
            response.Dispose();
            _ = DeleteExpiredAsync(partition, key);
            return null;
        }

        var encoding = response.Headers.ContentEncoding;
        return new PersistentCacheEntry(
            Content: new OwningStream(response),
            ContentLength: response.ContentLength,
            ExpiresAt: expiresAt,
            ContentEncoding: string.IsNullOrEmpty(encoding) ? null : encoding,
            Metadata: metadata);
    }

    /// <inheritdoc />
    public async ValueTask SetAsync(CachePartition partition, string key, ReadOnlyMemory<byte> bytes, PersistentCacheWriteOptions writeOptions, CancellationToken ct)
    {
        var stream = MemoryMarshal.TryGetArray(bytes, out var segment)
            ? new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false)
            : new MemoryStream(bytes.ToArray(), writable: false);
        await using (stream)
        {
            await PutAsync(partition, key, stream, writeOptions, ct);
        }

        logger.LogInformation("S3 SET partition={Partition} key={Key} bytes={Bytes}", partition, key, bytes.Length);
    }

    /// <inheritdoc />
    public async ValueTask SetStreamAsync(CachePartition partition, string key, Stream payload, PersistentCacheWriteOptions writeOptions, CancellationToken ct)
    {
        if (payload.CanSeek)
        {
            await PutAsync(partition, key, payload, writeOptions, ct);
        }
        else
        {
            await using var buffered = new MemoryStream();
            await payload.CopyToAsync(buffered, ct);
            buffered.Position = 0;
            await PutAsync(partition, key, buffered, writeOptions, ct);
        }

        logger.LogInformation("S3 SET partition={Partition} key={Key} (stream)", partition, key);
    }

    /// <inheritdoc />
    public async ValueTask RemoveAsync(CachePartition partition, string key, CancellationToken ct)
        => await s3.DeleteObjectAsync(options.Bucket, ObjectKey(partition, key), ct);

    private async Task PutAsync(CachePartition partition, string key, Stream content, PersistentCacheWriteOptions writeOptions, CancellationToken ct)
    {
        var request = new PutObjectRequest
        {
            BucketName = options.Bucket,
            Key = ObjectKey(partition, key),
            InputStream = content,
            AutoCloseStream = false,
            ContentType = writeOptions.ContentType,
        };
        if (!string.IsNullOrEmpty(writeOptions.ContentEncoding))
        {
            request.Headers.ContentEncoding = writeOptions.ContentEncoding;
        }
        if (writeOptions.ExpiresAt is { } expiresAt)
        {
            request.Metadata[ExpiresAtMetadataKey] = expiresAt.ToString("O", CultureInfo.InvariantCulture);
        }
        if (writeOptions.Metadata is not null)
        {
            foreach (var (name, value) in writeOptions.Metadata)
            {
                request.Metadata[name] = value;
            }
        }

        await s3.PutObjectAsync(request, ct);
    }

    private string ObjectKey(CachePartition partition, string key)
        => partition switch
        {
            CachePartition.GameData => $"{options.Containers.GameDataContainer}/{key}",
            CachePartition.Metadata => $"{options.Containers.MetadataContainer}/{key}",
            CachePartition.Events => $"{options.Containers.EventsContainer}/{key}",
            _ => throw new ArgumentOutOfRangeException(nameof(partition), partition, "Unknown cache partition."),
        };

    private async Task DeleteExpiredAsync(CachePartition partition, string key)
    {
        try
        {
            await s3.DeleteObjectAsync(options.Bucket, ObjectKey(partition, key));
        }
        catch (AmazonS3Exception ex)
        {
            logger.LogWarning(ex, "S3 DELETE partition={Partition} key={Key} failed", partition, key);
        }
    }

    private sealed class OwningStream(GetObjectResponse response) : Stream
    {
        private readonly Stream _inner = response.ResponseStream;

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => response.ContentLength;
        public override long Position { get => _inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => _inner.Read(buffer);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => _inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => _inner.ReadAsync(buffer, cancellationToken);
        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) => _inner.CopyToAsync(destination, bufferSize, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                response.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

/// <summary>
/// Configuration for <see cref="S3PersistentCache"/>, bound from the <c>S3Cache</c> section.
/// </summary>
public sealed class S3PersistentCacheOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "S3Cache";

    /// <summary>Bucket for every partition.</summary>
    public string Bucket { get; set; } = string.Empty;

    /// <summary>Key prefix of each partition.</summary>
    public BlobPersistentCacheOptions Containers { get; set; } = new();
}
