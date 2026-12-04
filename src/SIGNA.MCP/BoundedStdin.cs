using System.Text.Json;

namespace Signa.Mcp;

/// <summary>Aplica la cuota y rechaza claves JSON duplicadas antes del procesamiento del SDK.</summary>
internal sealed class BoundedStdin(Stream input) : Stream
{
    private readonly byte[] buffer = new byte[8192];
    private int buffered;
    private int consumed;
    private ReadOnlyMemory<byte> remaining;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }

    public override Task<int> ReadAsync(byte[] bytes, int offset, int count, CancellationToken token) =>
        ReadAsync(bytes.AsMemory(offset, count), token).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken token = default)
    {
        if (destination.Length == 0) return 0;
        if (remaining.IsEmpty) remaining = await ReadFrameAsync(token);
        var length = Math.Min(remaining.Length, destination.Length);
        remaining[..length].CopyTo(destination);
        remaining = remaining[length..];
        return length;
    }

    private async Task<ReadOnlyMemory<byte>> ReadFrameAsync(CancellationToken token)
    {
        using var frame = new MemoryStream();
        while (true)
        {
            if (consumed == buffered)
            {
                buffered = await input.ReadAsync(buffer, token).AsTask().WaitAsync(token);
                consumed = 0;
                if (buffered == 0)
                {
                    if (frame.Length != 0) throw new InvalidDataException("Trama MCP incompleta.");
                    return ReadOnlyMemory<byte>.Empty;
                }
            }
            var end = Array.IndexOf(buffer, (byte)'\n', consumed, buffered - consumed);
            var count = (end >= 0 ? end + 1 : buffered) - consumed;
            if (frame.Length + count > McpWire.MaxFrame) throw new InvalidDataException("Trama MCP demasiado grande.");
            frame.Write(buffer, consumed, count);
            consumed += count;
            if (end < 0) continue;
            var line = frame.GetBuffer().AsMemory(0, (int)frame.Length);
            using var json = JsonDocument.Parse(line, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 24 });
            return line;
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing)
    {
        if (disposing) input.Dispose();
        base.Dispose(disposing);
    }
}
