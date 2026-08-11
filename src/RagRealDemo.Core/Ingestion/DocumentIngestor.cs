using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pgvector;
using RagRealDemo.Core.Configuration;
using RagRealDemo.Core.Documents;
using RagRealDemo.Core.Persistence;
using RagRealDemo.Core.Tracing;

namespace RagRealDemo.Core.Ingestion;

/// <summary>
/// Turns a staged upload into a Ready Document: extract, guard, chunk, embed, persist.
/// Every failure path ends with the Document Failed and a reason recorded — a Document
/// is never left silently stuck in Processing.
///
/// Every run also records a Trace. Tracing is unconditional so that any document already in
/// the corpus can be walked through afterwards; a run you have to opt into tracing is a run
/// you cannot explain later.
/// </summary>
public sealed class DocumentIngestor(
    RagDbContext db,
    IEnumerable<ITextExtractor> extractors,
    PageAwareChunker chunker,
    IEmbeddingGenerator<string, Embedding<float>> embeddings,
    IUploadStaging staging,
    LiveTraceBus liveTrace,
    IOptions<ChunkingOptions> chunkingOptions,
    IOptions<EmbeddingOptions> embeddingOptions,
    IOptions<OpenAIOptions> openAIOptions,
    ILogger<DocumentIngestor> logger)
{
    private const int SampleVectorLength = 48;

    public async Task IngestAsync(IngestionRequest request, CancellationToken cancellationToken)
    {
        var documentId = request.DocumentId;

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

        var recorder = new TraceRecorder(stage => liveTrace.Publish(documentId, stage));
        RecordFingerprint(recorder, document, request.Outcome);

        try
        {
            var (extractor, pages) = Extract(document);
            var extractedCharacters = pages.Sum(p => p.Text.Length);
            var minimum = chunkingOptions.Value.MinimumExtractedCharacters;
            var hasTextLayer = extractedCharacters >= minimum;

            RecordExtraction(recorder, extractor, pages, extractedCharacters, minimum, hasTextLayer);

            if (!hasTextLayer)
            {
                throw new NoExtractableTextException(
                    $"Recovered only {extractedCharacters} characters of text. " +
                    "The file most likely has no text layer (a scanned PDF), and cannot be searched.");
            }

            var chunks = chunker.Chunk(pages);
            RecordChunking(recorder, chunks);

            var drafts = await EmbedAsync(chunks, cancellationToken);
            RecordEmbedding(recorder, chunks, drafts);

            document.MarkReady(drafts, openAIOptions.Value.EmbeddingModel, pages.Count);
            RecordStorage(recorder, document);

            await SaveTraceAsync(documentId, recorder, cancellationToken);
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
            RecordStorage(recorder, document);

            // A failed run is worth replaying too — a scanned PDF is the most instructive
            // failure this pipeline has, and the trace shows exactly where it stopped.
            await SaveTraceAsync(documentId, recorder, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);

            staging.Discard(documentId);
        }
        finally
        {
            liveTrace.Complete(documentId);
        }
    }

    private (ITextExtractor Extractor, IReadOnlyList<ExtractedPage> Pages) Extract(Document document)
    {
        var extractor = extractors.FirstOrDefault(e => e.CanHandle(document.ContentType, document.FileName))
            ?? throw new UnsupportedContentException(
                $"No extractor handles '{document.ContentType}' ({document.FileName}).");

        using var content = staging.Open(document.Id);
        return (extractor, extractor.Extract(content));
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

    private async Task SaveTraceAsync(Guid documentId, TraceRecorder recorder, CancellationToken cancellationToken)
    {
        var existing = await db.IngestionTraces.Where(t => t.DocumentId == documentId).ToListAsync(cancellationToken);
        db.IngestionTraces.RemoveRange(existing);
        db.IngestionTraces.Add(new IngestionTraceRecord(documentId, recorder.Stages));
    }

    private static void RecordFingerprint(TraceRecorder recorder, Document document, IntakeOutcome? outcome) =>
        recorder.Add(ms => new FingerprintStage
        {
            Title = "Fingerprint",
            Explanation =
                "Before anything else the file is hashed. The same bytes uploaded twice must not " +
                "become two documents, because every later search would then return the same " +
                "paragraph twice and the duplicate would crowd out a genuinely different answer.",
            Milliseconds = ms,
            ContentHash = document.ContentHash,
            ByteSize = document.ByteSize,
            SourceId = document.SourceId,
            Outcome = outcome?.ToString() ?? "Resumed"
        });

    private static void RecordExtraction(
        TraceRecorder recorder,
        ITextExtractor extractor,
        IReadOnlyList<ExtractedPage> pages,
        int characters,
        int minimum,
        bool hasTextLayer) =>
        recorder.Add(ms => new ExtractionStage
        {
            Title = "Extraction",
            Explanation =
                "A PDF is a drawing, not a document: the text has to be recovered from it. Pages are " +
                "kept separate so that every chunk can later say which page it came from. If almost " +
                "no text comes back the file is a scan — an image of words — and it is rejected here " +
                "rather than indexed as an empty document that silently answers nothing.",
            Milliseconds = ms,
            Extractor = extractor.GetType().Name,
            Pages = pages.Select(p => new TracedPage(p.PageNumber, p.Text)).ToList(),
            TotalCharacters = characters,
            MinimumRequired = minimum,
            HasTextLayer = hasTextLayer
        });

    private void RecordChunking(TraceRecorder recorder, IReadOnlyList<TextChunk> chunks) =>
        recorder.Add(ms => new ChunkingStage
        {
            Title = "Chunking",
            Explanation =
                "The text is cut into passages small enough to retrieve one at a time. Cuts prefer " +
                "paragraph boundaries, and each passage repeats a little of the one before it so that " +
                "a sentence spanning a cut is still findable from either side. No passage crosses a " +
                "page boundary — that is what makes a page citation truthful.",
            Milliseconds = ms,
            MaxCharacters = chunkingOptions.Value.MaxCharacters,
            OverlapCharacters = chunkingOptions.Value.OverlapCharacters,
            Chunks = chunks
                .Select((c, i) => new TracedChunk(i, c.PageNumber, c.Start, c.Length, c.OverlapLength, c.Text))
                .ToList()
        });

    private void RecordEmbedding(TraceRecorder recorder, IReadOnlyList<TextChunk> chunks, List<ChunkDraft> drafts) =>
        recorder.Add(ms => new EmbeddingStage
        {
            Title = "Embedding",
            Explanation =
                "Each passage is sent to a model that returns a list of numbers describing what it " +
                "means. Passages about similar things get similar numbers, which is the entire trick: " +
                "searching becomes measuring distance rather than matching words. They are sent in " +
                "batches because one request per passage would be needlessly slow.",
            Milliseconds = ms,
            Model = openAIOptions.Value.EmbeddingModel,
            Dimensions = EmbeddingOptions.Dimensions,
            BatchSize = Math.Max(1, embeddingOptions.Value.BatchSize),
            BatchCount = (int)Math.Ceiling(chunks.Count / (double)Math.Max(1, embeddingOptions.Value.BatchSize)),
            ChunkCount = chunks.Count,
            SampleVector = drafts.Count > 0
                ? drafts[0].Embedding.Memory.Span[..Math.Min(SampleVectorLength, EmbeddingOptions.Dimensions)].ToArray()
                : [],
            SampleChunkText = drafts.Count > 0 ? drafts[0].Text : ""
        });

    private static void RecordStorage(TraceRecorder recorder, Document document) =>
        recorder.Add(ms => new StorageStage
        {
            Title = "Storage",
            Explanation =
                "Passages and their vectors are written to Postgres, which can compare vectors " +
                "directly. Only now does the document become searchable — until this point it " +
                "existed but could not answer anything.",
            Milliseconds = ms,
            ChunkCount = document.Chunks.Count,
            PageCount = document.PageCount,
            Status = document.Status.ToString(),
            FailureReason = document.FailureReason
        });
}
