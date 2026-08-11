using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pgvector;
using RagRealDemo.Core.Configuration;
using RagRealDemo.Core.Documents;
using RagRealDemo.Core.Persistence;

namespace RagRealDemo.Core.Ingestion;

/// <summary>
/// Turns a staged upload into a Ready Document: extract, guard, chunk, embed, persist.
/// Every failure path ends with the Document Failed and a reason recorded — a Document
/// is never left silently stuck in Processing.
/// </summary>
public sealed class DocumentIngestor(
    RagDbContext db,
    IEnumerable<ITextExtractor> extractors,
    PageAwareChunker chunker,
    IEmbeddingGenerator<string, Embedding<float>> embeddings,
    IUploadStaging staging,
    IOptions<ChunkingOptions> chunkingOptions,
    IOptions<EmbeddingOptions> embeddingOptions,
    IOptions<OpenAIOptions> openAIOptions,
    ILogger<DocumentIngestor> logger)
{
    public async Task IngestAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var document = await db.Documents
            .Include(d => d.Chunks)
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);

        if (document is null)
        {
            logger.LogWarning("Ingestion requested for unknown document {DocumentId}", documentId);
            return;
        }

        if (document.Status is IngestionStatus.Ready)
        {
            return;
        }

        document.MarkProcessing();
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            var pages = Extract(document);
            var extractedCharacters = pages.Sum(p => p.Text.Length);

            if (extractedCharacters < chunkingOptions.Value.MinimumExtractedCharacters)
            {
                throw new NoExtractableTextException(
                    $"Recovered only {extractedCharacters} characters of text. " +
                    "The file most likely has no text layer (a scanned PDF), and cannot be searched.");
            }

            var chunks = chunker.Chunk(pages);
            var drafts = await EmbedAsync(chunks, cancellationToken);

            document.MarkReady(drafts, openAIOptions.Value.EmbeddingModel, pages.Count);
            await db.SaveChangesAsync(cancellationToken);

            staging.Discard(documentId);
            logger.LogInformation(
                "Ingested document {DocumentId} ({FileName}): {ChunkCount} chunks across {PageCount} pages",
                documentId, document.FileName, drafts.Count, pages.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Ingestion failed for document {DocumentId}", documentId);

            document.MarkFailed(ex.Message);
            await db.SaveChangesAsync(cancellationToken);
            staging.Discard(documentId);
        }
    }

    private IReadOnlyList<ExtractedPage> Extract(Document document)
    {
        var extractor = extractors.FirstOrDefault(e => e.CanHandle(document.ContentType, document.FileName))
            ?? throw new UnsupportedContentException(
                $"No extractor handles '{document.ContentType}' ({document.FileName}).");

        using var content = staging.Open(document.Id);
        return extractor.Extract(content);
    }

    private async Task<List<ChunkDraft>> EmbedAsync(IReadOnlyList<TextChunk> chunks, CancellationToken cancellationToken)
    {
        var drafts = new List<ChunkDraft>(chunks.Count);
        var batchSize = Math.Max(1, embeddingOptions.Value.BatchSize);

        foreach (var batch in chunks.Chunk(batchSize))
        {
            var generated = await embeddings.GenerateAsync(
                batch.Select(c => c.Text),
                cancellationToken: cancellationToken);

            for (var i = 0; i < batch.Length; i++)
            {
                var vector = generated[i].Vector.ToArray();
                if (vector.Length != EmbeddingOptions.Dimensions)
                {
                    throw new InvalidOperationException(
                        $"Embedding model '{openAIOptions.Value.EmbeddingModel}' returned {vector.Length} dimensions; " +
                        $"the schema is fixed at {EmbeddingOptions.Dimensions}. See ADR-0001.");
                }

                drafts.Add(new ChunkDraft(batch[i].PageNumber, batch[i].Text, new Vector(vector)));
            }
        }

        return drafts;
    }
}
