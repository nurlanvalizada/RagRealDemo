using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RagRealDemo.Core.Configuration;
using RagRealDemo.Core.Documents;
using RagRealDemo.Core.Ingestion;
using RagRealDemo.Core.Persistence;
using RagRealDemo.Core.Retrieval;
using RagRealDemo.Core.Tracing;
using Shouldly;

namespace RagRealDemo.Tests;

[Collection(nameof(PostgresCollection))]
public class IngestionAndSearchTests(PostgresFixture postgres) : IDisposable
{
    private const string Corpus = """
        The refund period is thirty days from the date of delivery. After thirty days
        no refund is available, though a store credit may be issued at our discretion.

        Shipping is free on orders over fifty euros. Orders below that threshold are
        charged a flat rate of four euros ninety.

        Warranty coverage lasts twenty-four months and covers manufacturing defects.
        Damage caused by misuse is not covered by the warranty.
        """;

    private readonly DeterministicEmbeddingGenerator _embeddings = new();
    private readonly FileSystemUploadStaging _staging = new(Path.Combine(Path.GetTempPath(), $"ragtests-{Guid.NewGuid():N}"));
    private readonly IngestionQueue _queue = new();

    public void Dispose() => GC.SuppressFinalize(this);

    [Fact]
    public async Task An_uploaded_document_becomes_searchable()
    {
        var documentId = await IngestAsync(Corpus, "policies.md");

        await using var db = postgres.CreateContext();
        var document = await db.Documents.Include(d => d.Chunks).FirstAsync(d => d.Id == documentId);

        // Surfacing the reason here turns "expected Ready, got Failed" into an actionable message.
        document.Status.ShouldBe(IngestionStatus.Ready, document.FailureReason);
        document.Chunks.ShouldNotBeEmpty();
        document.Chunks.ShouldAllBe(c => c.EmbeddingModel == "text-embedding-3-small");

        var hits = await SearchAsync("refund period thirty days", documentId);

        hits.ShouldNotBeEmpty();
        hits[0].Text.ShouldContain("refund");
        hits[0].FileName.ShouldBe("policies.md");
        hits[0].PageNumber.ShouldBe(1);
    }

    [Fact]
    public async Task Ingestion_records_a_replayable_trace()
    {
        var documentId = await IngestAsync(Corpus + "\n\nA line unique to the trace test.", "traced.md");

        await using var db = postgres.CreateContext();
        var record = await db.IngestionTraces.SingleAsync(t => t.DocumentId == documentId);
        var stages = record.Stages();

        stages.Select(s => s.Title).ShouldBe(["Fingerprint", "Extraction", "Chunking", "Embedding", "Storage"]);
        stages.ShouldAllBe(s => s.Explanation.Length > 0);

        var extraction = stages.OfType<ExtractionStage>().Single();
        var chunking = stages.OfType<ChunkingStage>().Single();

        // The whole visualisation rests on this: chunk offsets must index into the page text
        // the trace stored. If they drift apart, every boundary drawn on screen is fiction.
        foreach (var chunk in chunking.Chunks)
        {
            var page = extraction.Pages.Single(p => p.PageNumber == chunk.PageNumber);
            page.Text.Substring(chunk.Start, chunk.Length).ShouldBe(chunk.Text);
        }
    }

    [Fact]
    public async Task A_failed_ingestion_still_records_its_trace()
    {
        // Distinct bytes from the other too-short fixture: identical content would dedupe to
        // that test's document, whose staged upload has already been discarded.
        var documentId = await IngestAsync("a scan", "scanned-traced.md");

        await using var db = postgres.CreateContext();
        var stages = (await db.IngestionTraces.SingleAsync(t => t.DocumentId == documentId)).Stages();

        // A scanned PDF is the most instructive failure here, so the run that rejects one
        // has to be replayable — it stops after Extraction and says why.
        stages.Select(s => s.Title).ShouldBe(["Fingerprint", "Extraction", "Storage"]);
        stages.OfType<ExtractionStage>().Single().HasTextLayer.ShouldBeFalse();
        stages.OfType<StorageStage>().Single().Status.ShouldBe("Failed");
    }

    [Fact]
    public async Task A_query_unrelated_to_the_corpus_returns_nothing()
    {
        var documentId = await IngestAsync(Corpus + "\n\nA line unique to the relevance test.", "policies-2.md");

        // The distance floor is what lets the agent say "not in the corpus" instead of
        // being handed the least-bad rows and confabulating over them.
        var hits = await SearchAsync("photosynthesis chloroplast stomata xylem", documentId);

        hits.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_file_with_no_extractable_text_fails_with_a_reason()
    {
        var documentId = await IngestAsync("tiny", "scanned.md");

        await using var db = postgres.CreateContext();
        var document = await db.Documents.FirstAsync(d => d.Id == documentId);

        document.Status.ShouldBe(IngestionStatus.Failed);
        document.FailureReason.ShouldNotBeNull();
        document.FailureReason.ShouldContain("text layer");
    }

    [Fact]
    public async Task Uploading_the_same_bytes_twice_does_not_duplicate_chunks()
    {
        var content = Corpus + "\n\nA sentence that makes this file unique among the tests.";

        var first = await IngestAsync(content, "duplicate.md");
        var second = await AcceptAsync(content, "duplicate-renamed.md", sourceId: null);

        second.Outcome.ShouldBe(IntakeOutcome.Duplicate);
        second.DocumentId.ShouldBe(first);

        await using var db = postgres.CreateContext();
        (await db.Documents.CountAsync(d => d.ContentHash == Hash(content))).ShouldBe(1);
    }

    [Fact]
    public async Task Re_uploading_a_source_id_replaces_the_previous_revision()
    {
        const string sourceId = "handbook";
        var v1 = Corpus + "\n\nRevision one says the escalation contact is Dana.";
        var v2 = Corpus + "\n\nRevision two says the escalation contact is Morgan.";

        var first = await AcceptAsync(v1, "handbook.md", sourceId);
        await RunIngestionAsync(first.DocumentId);

        var second = await AcceptAsync(v2, "handbook.md", sourceId);
        second.Outcome.ShouldBe(IntakeOutcome.Replaced);
        second.DocumentId.ShouldBe(first.DocumentId);
        await RunIngestionAsync(second.DocumentId);

        var hits = await SearchAsync("escalation contact", second.DocumentId);

        // The superseded revision must be gone from the index, not merely outranked.
        hits.ShouldNotBeEmpty();
        hits.ShouldAllBe(h => !h.Text.Contains("Dana"));
        hits.ShouldContain(h => h.Text.Contains("Morgan"));
    }

    [Fact]
    public async Task Deleting_a_document_removes_its_chunks()
    {
        var documentId = await IngestAsync(Corpus + "\n\nUnique marker for the deletion test.", "deletable.md");

        await using (var db = postgres.CreateContext())
        {
            var document = await db.Documents.FirstAsync(d => d.Id == documentId);
            db.Documents.Remove(document);
            await db.SaveChangesAsync();
        }

        await using var verify = postgres.CreateContext();
        (await verify.Chunks.CountAsync(c => c.DocumentId == documentId)).ShouldBe(0);
    }

    private async Task<Guid> IngestAsync(string content, string fileName)
    {
        var result = await AcceptAsync(content, fileName, sourceId: null);
        await RunIngestionAsync(result.DocumentId);
        return result.DocumentId;
    }

    private async Task<IntakeResult> AcceptAsync(string content, string fileName, string? sourceId)
    {
        await using var db = postgres.CreateContext();
        var intake = new DocumentIntake(db, _staging, _queue);

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        return await intake.AcceptAsync(stream, fileName, "text/markdown", sourceId, CancellationToken.None);
    }

    private async Task RunIngestionAsync(Guid documentId)
    {
        await using var db = postgres.CreateContext();

        var chunking = Options.Create(new ChunkingOptions());
        var ingestor = new DocumentIngestor(
            db,
            [new PlainTextExtractor(), new PdfTextExtractor()],
            new PageAwareChunker(chunking),
            _embeddings,
            _staging,
            new LiveTraceBus(),
            chunking,
            Options.Create(new EmbeddingOptions()),
            Options.Create(new OpenAIOptions()),
            NullLogger<DocumentIngestor>.Instance);

        await ingestor.IngestAsync(new IngestionRequest(documentId, IntakeOutcome.Accepted), CancellationToken.None);
    }

    /// <summary>
    /// Scoped to one document by default: the tests share a database, and their corpora are
    /// deliberately similar, so an unscoped search would rank a sibling test's chunks first.
    /// </summary>
    private async Task<IReadOnlyList<SearchHit>> SearchAsync(string query, Guid? documentId = null)
    {
        await using var db = postgres.CreateContext();

        // The production floor of 0.6 is tuned for real embeddings. The deterministic
        // stand-in is a hashed bag of words, where a short query sits much further from a
        // long passage even when they are about the same thing, so the floor is relaxed
        // here. Unrelated text shares no vocabulary at all and still lands at distance 1.
        var options = Options.Create(new RetrievalOptions { MaxDistance = 0.95 });
        var search = new ChunkSearch(db, _embeddings, options);

        return await search.SearchAsync(query, documentId, CancellationToken.None);
    }

    private static string Hash(string content)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexStringLower(bytes);
    }
}
