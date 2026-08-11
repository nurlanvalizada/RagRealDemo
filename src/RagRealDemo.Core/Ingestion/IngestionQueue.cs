using System.Threading.Channels;

namespace RagRealDemo.Core.Ingestion;

/// <summary>
/// Hands accepted documents to the background worker. In-process and unbounded-but-small:
/// a restart loses queued work, which is why <see cref="IngestionWorker"/> also re-queues
/// anything left Pending at startup.
/// </summary>
public sealed class IngestionQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions
    {
        SingleReader = true
    });

    public ValueTask EnqueueAsync(Guid documentId, CancellationToken cancellationToken = default) =>
        _channel.Writer.WriteAsync(documentId, cancellationToken);

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
