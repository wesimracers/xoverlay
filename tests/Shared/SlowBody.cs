using System.Text;
using System.Threading.Channels;
using Wsr.Core.Net;

namespace Wsr.Tests;

/// <summary>An answer from the web that arrives bit by bit, when the test says so.</summary>
internal sealed class SlowBody(CancellationToken stop = default) : AnswerStream
{
    private readonly Channel<byte[]> _parts = Channel.CreateUnbounded<byte[]>();
    private ReadOnlyMemory<byte> _rest;

    public void Add(byte[] part) => _parts.Writer.TryWrite(part);

    public void Add(string part) => Add(Encoding.UTF8.GetBytes(part));

    /// <summary>As the AI services send their news.</summary>
    public SlowBody Events(params string[] entries)
    {
        foreach (var entry in entries) Add($"data: {entry}\n\n");
        return this;
    }

    public void End(Exception? broken = null) => _parts.Writer.TryComplete(broken);

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        using var both = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stop);
        if (_rest.IsEmpty)
        {
            if (!await _parts.Reader.WaitToReadAsync(both.Token) || !_parts.Reader.TryRead(out var part)) return 0;
            _rest = part;
        }
        var count = Math.Min(buffer.Length, _rest.Length);
        _rest[..count].CopyTo(buffer);
        _rest = _rest[count..];
        return count;
    }
}
