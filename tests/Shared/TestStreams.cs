namespace ProMoq.Tests.Shared;

/// <summary>
/// A forward-only upload stream like Blazor's browser file stream: async reads only, no seeking, no length. Serves
/// <paramref name="content"/>, then (if <paramref name="endless"/>) zero bytes forever. Reads at most
/// <paramref name="maxReadSize"/> bytes per call.
/// </summary>
public sealed class AsyncOnlyStream(byte[] content, bool endless = false, int maxReadSize = int.MaxValue, Exception? failAfterContent = null)
    : Stream
{
    private long _position;

    /// <summary>Total bytes handed out so far.</summary>
    public long BytesRead => _position;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var count = Math.Min(buffer.Length, maxReadSize);
        if (_position < content.Length)
        {
            count = (int)Math.Min(count, content.Length - _position);
            content.AsMemory((int)_position, count).CopyTo(buffer);
        }
        else if (failAfterContent is not null)
        {
            throw failAfterContent;
        }
        else if (endless)
        {
            buffer.Span[..count].Clear();
        }
        else
        {
            count = 0;
        }

        _position += count;
        return ValueTask.FromResult(count);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException("Synchronous reads are not supported.");

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
