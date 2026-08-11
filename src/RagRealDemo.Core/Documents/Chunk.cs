using Pgvector;

namespace RagRealDemo.Core.Documents;

/// <summary>
/// A contiguous span of one Document's text, small enough to be retrieved and
/// reasoned over on its own. Created only by <see cref="Document.MarkReady"/> —
/// a Chunk has no existence apart from its Document.
/// </summary>
public sealed class Chunk
{
    private Chunk()
    {
        // EF Core materialisation.
        Text = null!;
        Embedding = null!;
        EmbeddingModel = null!;
    }

    internal Chunk(Guid documentId, int ordinal, int pageNumber, string text, Vector embedding, string embeddingModel)
    {
        Id = Guid.CreateVersion7();
        DocumentId = documentId;
        Ordinal = ordinal;
        PageNumber = pageNumber;
        Text = text;
        Embedding = embedding;
        EmbeddingModel = embeddingModel;
    }

    public Guid Id { get; private set; }

    public Guid DocumentId { get; private set; }

    /// <summary>Position within the Document, so retrieved chunks can be put back in order.</summary>
    public int Ordinal { get; private set; }

    /// <summary>1-based page this chunk came from. This is what a Citation points at.</summary>
    public int PageNumber { get; private set; }

    public string Text { get; private set; }

    public Vector Embedding { get; private set; }

    /// <summary>
    /// The model that produced <see cref="Embedding"/>. Recorded so that a future
    /// re-embed can find stale rows incrementally — see ADR-0001.
    /// </summary>
    public string EmbeddingModel { get; private set; }
}
