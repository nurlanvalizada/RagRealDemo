using System.Collections.Concurrent;
using System.Threading.Channels;

namespace RagRealDemo.Core.Tracing;

/// <summary>
/// Carries stages to a browser watching an ingestion happen. Deliberately not load-bearing:
/// the trace is persisted regardless, and this only exists so the first viewing can be live.
/// If nobody is watching, nothing is buffered — a stage carries a document's full page text,
/// and holding that for a viewer who never arrives would be a leak.
/// </summary>
public sealed class LiveTraceBus
{
    private readonly ConcurrentDictionary<Guid, Channel<TraceStage>> _channels = new();

    public void Publish(Guid documentId, TraceStage stage)
    {
        if (_channels.TryGetValue(documentId, out var channel))
        {
            channel.Writer.TryWrite(stage);
        }
    }

    public void Complete(Guid documentId)
    {
        if (_channels.TryRemove(documentId, out var channel))
        {
            channel.Writer.TryComplete();
        }
    }

    /// <summary>
    /// Watches one document. Subscribing is what makes the bus start buffering for it, so a
    /// viewer who arrives mid-ingestion sees the remaining stages and replays the rest.
    /// </summary>
    public async IAsyncEnumerable<TraceStage> WatchAsync(
        Guid documentId,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var channel = _channels.GetOrAdd(documentId, _ => Channel.CreateUnbounded<TraceStage>());

        try
        {
            await foreach (var stage in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return stage;
            }
        }
        finally
        {
            _channels.TryRemove(documentId, out _);
        }
    }
}
