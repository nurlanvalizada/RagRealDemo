using Pgvector;

namespace RagRealDemo.Core.Documents;

/// <summary>
/// A single uploaded source file and everything derived from it. The aggregate
/// root: Chunks are only ever created or replaced through this type, so a
/// Document can never be Ready while holding another revision's chunks.
/// </summary>
public sealed class Document
{
    private readonly List<Chunk> _chunks = [];

    private Document()
    {
        // EF Core materialisation.
        FileName = null!;
        ContentType = null!;
        ContentHash = null!;
    }

    private Document(string fileName, string contentType, string contentHash, long byteSize, string? sourceId)
    {
        Id = Guid.CreateVersion7();
        FileName = fileName;
        ContentType = contentType;
        ContentHash = contentHash;
        ByteSize = byteSize;
        SourceId = sourceId;
        Status = IngestionStatus.Pending;
        CreatedAt = DateTimeOffset.UtcNow;
    }

    public Guid Id { get; private set; }

    public string FileName { get; private set; }

    public string ContentType { get; private set; }

    /// <summary>Fingerprint of the uploaded bytes. Two uploads sharing one are the same file.</summary>
    public string ContentHash { get; private set; }

    public long ByteSize { get; private set; }

    /// <summary>
    /// Caller-owned identifier for the real-world thing this Document represents.
    /// Two uploads sharing a Source Id are two revisions of one thing.
    /// </summary>
    public string? SourceId { get; private set; }

    public IngestionStatus Status { get; private set; }

    /// <summary>Why ingestion failed. Only set when <see cref="Status"/> is Failed.</summary>
    public string? FailureReason { get; private set; }

    public int PageCount { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? IngestedAt { get; private set; }

    public IReadOnlyList<Chunk> Chunks => _chunks;

    public static Document Accept(string fileName, string contentType, string contentHash, long byteSize, string? sourceId) =>
        new(fileName, contentType, contentHash, byteSize, sourceId);

    public void MarkProcessing()
    {
        // Processing is allowed as a starting point: a restart mid-ingest strands documents
        // in that state, and the worker re-queues them rather than leaving them stuck.
        RequireStatus(IngestionStatus.Pending, IngestionStatus.Failed, IngestionStatus.Processing);
        Status = IngestionStatus.Processing;
        FailureReason = null;
    }

    /// <summary>
    /// Replaces every chunk with a freshly extracted set and makes the Document searchable.
    /// Replacement rather than append is what keeps a re-ingested revision from
    /// leaving its predecessor's chunks behind to pollute Search.
    /// </summary>
    public void MarkReady(IEnumerable<ChunkDraft> drafts, string embeddingModel, int pageCount)
    {
        RequireStatus(IngestionStatus.Processing);

        _chunks.Clear();
        var ordinal = 0;
        foreach (var draft in drafts)
        {
            _chunks.Add(new Chunk(Id, ordinal++, draft.PageNumber, draft.Text, draft.Embedding, embeddingModel));
        }

        if (_chunks.Count == 0)
        {
            throw new InvalidOperationException("A Document cannot become Ready with no chunks.");
        }

        PageCount = pageCount;
        Status = IngestionStatus.Ready;
        IngestedAt = DateTimeOffset.UtcNow;
        FailureReason = null;
    }

    public void MarkFailed(string reason)
    {
        _chunks.Clear();
        Status = IngestionStatus.Failed;
        FailureReason = reason;
    }

    /// <summary>Re-ingestion of the same Source Id: drop the previous revision's chunks first.</summary>
    public void ResetForReingestion(string fileName, string contentType, string contentHash, long byteSize)
    {
        _chunks.Clear();
        FileName = fileName;
        ContentType = contentType;
        ContentHash = contentHash;
        ByteSize = byteSize;
        PageCount = 0;
        IngestedAt = null;
        FailureReason = null;
        Status = IngestionStatus.Pending;
    }

    private void RequireStatus(params IngestionStatus[] allowed)
    {
        if (!allowed.Contains(Status))
        {
            throw new InvalidOperationException(
                $"Document {Id} is {Status}; expected one of {string.Join(", ", allowed)}.");
        }
    }
}

/// <summary>An extracted chunk with its embedding, before it belongs to a Document.</summary>
public readonly record struct ChunkDraft(int PageNumber, string Text, Vector Embedding);
