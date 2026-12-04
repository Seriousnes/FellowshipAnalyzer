using System.Collections.Concurrent;

using FellowshipAnalyzer.Api.Core.Caching;

namespace FellowshipAnalyzer.Api.Server.Tests;

/// <summary>
/// In-memory <see cref="IPersistentCache"/> with the read shape of <see cref="S3PersistentCache"/>:
/// <see cref="GetAsync"/> returns the stored bytes through a stream with <c>CanSeek</c> false, and
/// reports the stored byte count and content encoding as written. <see cref="SetAsync"/> completes synchronously.
/// </summary>
public sealed class NonSeekablePersistentCache : IPersistentCache
{
    private readonly ConcurrentDictionary<(CachePartition, string), (byte[] Bytes, PersistentCacheWriteOptions Options)> _entries = new();

    public ValueTask<PersistentCacheEntry?> GetAsync(CachePartition partition, string key, CancellationToken ct) =>
        ValueTask.FromResult(
            _entries.TryGetValue((partition, key), out var entry)
                ? new PersistentCacheEntry(
                    new NonSeekableStream(entry.Bytes),
                    entry.Bytes.Length,
                    entry.Options.ExpiresAt,
                    entry.Options.ContentEncoding,
                    [])
                : null);

    public ValueTask SetAsync(CachePartition partition, string key, ReadOnlyMemory<byte> bytes, PersistentCacheWriteOptions writeOptions, CancellationToken ct)
    {
        _entries[(partition, key)] = (bytes.ToArray(), writeOptions);
        return ValueTask.CompletedTask;
    }

    public ValueTask SetStreamAsync(CachePartition partition, string key, Stream payload, PersistentCacheWriteOptions writeOptions, CancellationToken ct)
    {
        using var buffered = new MemoryStream();
        payload.CopyTo(buffered);
        _entries[(partition, key)] = (buffered.ToArray(), writeOptions);
        return ValueTask.CompletedTask;
    }

    public ValueTask RemoveAsync(CachePartition partition, string key, CancellationToken ct)
    {
        _entries.TryRemove((partition, key), out _);
        return ValueTask.CompletedTask;
    }

    private sealed class NonSeekableStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream _inner = new(bytes, writable: false);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => bytes.Length;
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
                _inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
