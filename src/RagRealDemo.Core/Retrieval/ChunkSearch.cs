using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using RagRealDemo.Core.Configuration;
using RagRealDemo.Core.Documents;
using RagRealDemo.Core.Persistence;

namespace RagRealDemo.Core.Retrieval;

/// <summary>A retrieved Chunk and how far its Embedding sat from the Query's.</summary>
public sealed record SearchHit(
    Guid ChunkId,
    Guid DocumentId,
    string FileName,
    int PageNumber,
    string Text,
    double Distance);

/// <summary>
/// A candidate considered by one search, and whether it survived the distance floor.
/// The rejected ones are kept because they explain the floor better than the accepted
/// ones do: seeing what was nearly relevant is how the threshold stops being arbitrary.
/// </summary>
public sealed record SearchCandidate(SearchHit Hit, bool Accepted);

/// <summary>
/// Finds the Chunks whose Embeddings sit closest to a Query's. Returns evidence and
/// nothing else — composing an Answer is the Agent's job, not this type's.
/// </summary>
public sealed class ChunkSearch(
    RagDbContext db,
    IEmbeddingGenerator<string, Embedding<float>> embeddings,
    IOptions<RetrievalOptions> options)
{
    public async Task<IReadOnlyList<SearchHit>> SearchAsync(
        string query,
        Guid? documentId = null,
        CancellationToken cancellationToken = default)
    {
        var candidates = await SearchCandidatesAsync(query, documentId, cancellationToken);
        return candidates.Where(c => c.Accepted).Select(c => c.Hit).ToList();
    }

    /// <summary>
    /// The same search, but returning everything it looked at rather than only what passed.
    /// Used by tracing; ordinary retrieval takes <see cref="SearchAsync"/> and never sees
    /// the rejects, because handing the agent near-misses is exactly what the floor prevents.
    /// </summary>
    public async Task<IReadOnlyList<SearchCandidate>> SearchCandidatesAsync(
        string query,
        Guid? documentId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var generated = await embeddings.GenerateAsync([query], cancellationToken: cancellationToken);
        var queryVector = new Vector(generated[0].Vector.ToArray());

        var candidates = db.Chunks
            .Join(
                db.Documents.Where(d => d.Status == IngestionStatus.Ready),
                chunk => chunk.DocumentId,
                document => document.Id,
                (chunk, document) => new { chunk, document });

        if (documentId is { } id)
        {
            candidates = candidates.Where(x => x.document.Id == id);
        }

        // Exact scan, no ANN index — deliberate, see ADR-0003.
        var hits = await candidates
            .Select(x => new
            {
                x.chunk.Id,
                x.chunk.DocumentId,
                x.document.FileName,
                x.chunk.PageNumber,
                x.chunk.Text,
                Distance = x.chunk.Embedding.CosineDistance(queryVector)
            })
            .OrderBy(x => x.Distance)
            .Take(options.Value.TopK)
            .ToListAsync(cancellationToken);

        // The distance floor is applied after ordering rather than in SQL so that a
        // query matching nothing returns empty instead of returning the least-bad rows.
        return hits
            .Select(h => new SearchCandidate(
                new SearchHit(h.Id, h.DocumentId, h.FileName, h.PageNumber, h.Text, h.Distance),
                h.Distance <= options.Value.MaxDistance))
            .ToList();
    }
}
