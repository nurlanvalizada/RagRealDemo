using System.Threading.Channels;

namespace RagRealDemo.Core.Ingestion;

/// <summary>
/// A document waiting to be ingested. Carries the intake outcome so the trace can open with
/// what the fingerprint decided — by the time the worker runs, that decision is no longer
/// recoverable from the database. Null when the run was resumed after a restart and the
/// original decision is genuinely unknown.
/// </summary>
public readonly record struct IngestionRequest(Guid DocumentId, IntakeOutcome? Outcome);

/// <summary>
/// Hands accepted documents to the background worker. In-process and unbounded-but-small:
/// a restart loses queued work, which is why <see cref="IngestionWorker"/> also re-queues
/// anything left Pending at startup.
/// </summary>
public sealed class IngestionQueue
{
    private readonly Channel<IngestionRequest> _channel = Channel.CreateUnbounded<IngestionRequest>(new UnboundedChannelOptions
    {
        SingleReader = true
    });

    public ValueTask EnqueueAsync(IngestionRequest request, CancellationToken cancellationToken = default) =>
        _channel.Writer.WriteAsync(request, cancellationToken);

    public IAsyncEnumerable<IngestionRequest> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
