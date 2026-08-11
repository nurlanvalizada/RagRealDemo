using Pgvector;
using RagRealDemo.Core.Configuration;
using RagRealDemo.Core.Documents;
using Shouldly;

namespace RagRealDemo.Tests;

public class DocumentTests
{
    private static Document Accepted() =>
        Document.Accept("contract.pdf", "application/pdf", "hash-1", 1024, sourceId: "contract");

    private static ChunkDraft Draft(string text, int page = 1) =>
        new(page, text, new Vector(new float[EmbeddingOptions.Dimensions]));

    [Fact]
    public void Re_ingestion_replaces_chunks_rather_than_appending()
    {
        var document = Accepted();
        document.MarkProcessing();
        document.MarkReady([Draft("first revision")], "test-model", pageCount: 1);

        document.ResetForReingestion("contract-v2.pdf", "application/pdf", "hash-2", 2048);
        document.MarkProcessing();
        document.MarkReady([Draft("second revision")], "test-model", pageCount: 1);

        // The previous revision's text must not survive, or every search hits both copies.
        document.Chunks.Count.ShouldBe(1);
        document.Chunks.Single().Text.ShouldBe("second revision");
        document.FileName.ShouldBe("contract-v2.pdf");
    }

    [Fact]
    public void A_document_cannot_become_ready_with_no_chunks()
    {
        var document = Accepted();
        document.MarkProcessing();

        Should.Throw<InvalidOperationException>(() => document.MarkReady([], "test-model", pageCount: 0));
    }

    [Fact]
    public void Failure_clears_chunks_and_records_the_reason()
    {
        var document = Accepted();
        document.MarkProcessing();
        document.MarkReady([Draft("text")], "test-model", pageCount: 1);

        document.MarkFailed("no text layer");

        document.Status.ShouldBe(IngestionStatus.Failed);
        document.FailureReason.ShouldBe("no text layer");
        document.Chunks.ShouldBeEmpty();
    }

    [Fact]
    public void A_failed_document_can_be_retried()
    {
        var document = Accepted();
        document.MarkProcessing();
        document.MarkFailed("transient embedding error");

        document.MarkProcessing();
        document.MarkReady([Draft("recovered")], "test-model", pageCount: 1);

        document.Status.ShouldBe(IngestionStatus.Ready);
        document.FailureReason.ShouldBeNull();
    }

    [Fact]
    public void Chunks_are_numbered_in_order()
    {
        var document = Accepted();
        document.MarkProcessing();

        document.MarkReady([Draft("a", 1), Draft("b", 1), Draft("c", 2)], "test-model", pageCount: 2);

        document.Chunks.Select(c => c.Ordinal).ShouldBe([0, 1, 2]);
        document.Chunks.Select(c => c.PageNumber).ShouldBe([1, 1, 2]);
    }
}
