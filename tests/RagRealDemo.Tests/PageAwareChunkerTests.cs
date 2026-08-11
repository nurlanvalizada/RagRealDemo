using Microsoft.Extensions.Options;
using RagRealDemo.Core.Configuration;
using RagRealDemo.Core.Ingestion;
using Shouldly;

namespace RagRealDemo.Tests;

public class PageAwareChunkerTests
{
    private static PageAwareChunker Chunker(int max = 200, int overlap = 40) =>
        new(Options.Create(new ChunkingOptions { MaxCharacters = max, OverlapCharacters = overlap }));

    [Fact]
    public void Chunks_never_span_two_pages()
    {
        var pages = new[]
        {
            new ExtractedPage(1, "Alpha text on the first page."),
            new ExtractedPage(2, "Beta text on the second page.")
        };

        var chunks = Chunker().Chunk(pages);

        // Every chunk carries exactly one page number, which is what a Citation points at.
        chunks.ShouldAllBe(c => c.Text.Contains("Alpha") ^ c.Text.Contains("Beta"));
        chunks.Single(c => c.Text.Contains("Alpha")).PageNumber.ShouldBe(1);
        chunks.Single(c => c.Text.Contains("Beta")).PageNumber.ShouldBe(2);
    }

    [Fact]
    public void Long_pages_split_into_several_chunks()
    {
        var paragraph = string.Join(" ", Enumerable.Repeat("word", 100));
        var page = new ExtractedPage(1, $"{paragraph}\n\n{paragraph}\n\n{paragraph}");

        var chunks = Chunker(max: 200).Chunk([page]);

        chunks.Count.ShouldBeGreaterThan(1);
        chunks.ShouldAllBe(c => c.PageNumber == 1);
    }

    [Fact]
    public void Chunks_stay_close_to_the_size_budget()
    {
        var paragraphs = Enumerable.Range(0, 20).Select(i => $"Paragraph {i} with a handful of words in it.");
        var page = new ExtractedPage(1, string.Join("\n\n", paragraphs));

        var chunks = Chunker(max: 200, overlap: 40).Chunk([page]);

        // Overlap is prepended to the next chunk, so the budget can be exceeded by that much but no more.
        chunks.ShouldAllBe(c => c.Text.Length <= 200 + 40);
    }

    [Fact]
    public void Empty_pages_produce_no_chunks()
    {
        var chunks = Chunker().Chunk([new ExtractedPage(1, "   "), new ExtractedPage(2, "")]);

        chunks.ShouldBeEmpty();
    }

    [Fact]
    public void Every_chunk_is_a_verbatim_slice_of_its_page()
    {
        var paragraphs = Enumerable.Range(0, 30).Select(i => $"Paragraph {i} carries a few words of its own.");
        var page = new ExtractedPage(1, string.Join("\n\n", paragraphs));

        var chunks = Chunker(max: 200, overlap: 40).Chunk([page]);

        // The visualisation draws chunks over the page text using these offsets. If a chunk
        // is not literally the text at that offset, every boundary it draws is a lie.
        chunks.ShouldAllBe(c => c.Start >= 0 && c.End <= page.Text.Length);
        foreach (var chunk in chunks)
        {
            page.Text.Substring(chunk.Start, chunk.Length).ShouldBe(chunk.Text);
        }
    }

    [Fact]
    public void Chunks_advance_through_the_page_in_order()
    {
        var paragraphs = Enumerable.Range(0, 30).Select(i => $"Paragraph {i} carries a few words of its own.");
        var page = new ExtractedPage(1, string.Join("\n\n", paragraphs));

        var chunks = Chunker(max: 200, overlap: 40).Chunk([page]);

        chunks.Select(c => c.CoreStart).ShouldBeInOrder();
        chunks[0].OverlapLength.ShouldBe(0, "the first chunk on a page has nothing to repeat");
        chunks.Skip(1).ShouldAllBe(c => c.OverlapLength > 0);
    }

    [Fact]
    public void Paragraphs_separated_by_windows_line_endings_still_split()
    {
        // "\r\n\r\n" contains no "\n\n", so a substring search would treat a whole
        // Windows-authored page as one unsplittable paragraph.
        var page = new ExtractedPage(1, string.Join("\r\n\r\n", Enumerable.Repeat("A short paragraph here.", 20)));

        var chunks = Chunker(max: 120, overlap: 20).Chunk([page]);

        chunks.Count.ShouldBeGreaterThan(1);
        chunks.ShouldAllBe(c => c.Length <= 120 + 20);
    }

    [Fact]
    public void Consecutive_chunks_overlap()
    {
        var paragraphs = Enumerable.Range(0, 10).Select(i => $"Sentence number {i} lives here.");
        var page = new ExtractedPage(1, string.Join("\n\n", paragraphs));

        var chunks = Chunker(max: 120, overlap: 40).Chunk([page]);

        chunks.Count.ShouldBeGreaterThan(1);

        // The tail of one chunk reappears at the head of the next, so meaning that straddles
        // a boundary is still retrievable from at least one side of it.
        var tail = chunks[0].Text[^20..];
        chunks[1].Text.ShouldContain(tail);
    }
}
