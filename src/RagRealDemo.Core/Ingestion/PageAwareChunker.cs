using Microsoft.Extensions.Options;
using RagRealDemo.Core.Configuration;

namespace RagRealDemo.Core.Ingestion;

public readonly record struct TextChunk(int PageNumber, string Text);

/// <summary>
/// Splits extracted pages into retrievable chunks. A chunk never straddles a page
/// boundary, so every chunk carries exactly one page number — which is what makes
/// a Citation possible.
/// </summary>
public sealed class PageAwareChunker(IOptions<ChunkingOptions> options)
{
    private static readonly string[] ParagraphSeparators = ["\r\n\r\n", "\n\n"];

    private readonly ChunkingOptions _options = options.Value;

    public IReadOnlyList<TextChunk> Chunk(IEnumerable<ExtractedPage> pages)
    {
        var chunks = new List<TextChunk>();

        foreach (var page in pages)
        {
            foreach (var text in SplitPage(page.Text))
            {
                chunks.Add(new TextChunk(page.PageNumber, text));
            }
        }

        return chunks;
    }

    private IEnumerable<string> SplitPage(string pageText)
    {
        if (string.IsNullOrWhiteSpace(pageText))
        {
            yield break;
        }

        var max = _options.MaxCharacters;
        var overlap = Math.Min(_options.OverlapCharacters, max / 2);

        // Prefer paragraph boundaries: packing whole paragraphs keeps a chunk's
        // meaning intact far more often than slicing at a fixed offset does.
        var paragraphs = pageText
            .Split(ParagraphSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim())
            .Where(p => p.Length > 0);

        var current = new System.Text.StringBuilder();

        foreach (var paragraph in paragraphs)
        {
            if (paragraph.Length > max)
            {
                if (current.Length > 0)
                {
                    yield return current.ToString();
                    current.Clear();
                }

                foreach (var slice in SliceWithOverlap(paragraph, max, overlap))
                {
                    yield return slice;
                }

                continue;
            }

            if (current.Length > 0 && current.Length + paragraph.Length + 2 > max)
            {
                var completed = current.ToString();
                yield return completed;

                current.Clear();
                if (overlap > 0 && completed.Length > overlap)
                {
                    current.Append(completed[^overlap..]).Append("\n\n");
                }
            }

            if (current.Length > 0)
            {
                current.Append("\n\n");
            }

            current.Append(paragraph);
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }

    /// <summary>Last resort for a paragraph that exceeds the budget on its own: slice it, preferring sentence ends.</summary>
    private static IEnumerable<string> SliceWithOverlap(string text, int max, int overlap)
    {
        var start = 0;
        while (start < text.Length)
        {
            var length = Math.Min(max, text.Length - start);
            var end = start + length;

            if (end < text.Length)
            {
                var breakPoint = text.LastIndexOfAny(['.', '!', '?', '\n'], end - 1, Math.Min(length, 200));
                if (breakPoint > start)
                {
                    end = breakPoint + 1;
                }
            }

            var slice = text[start..end].Trim();
            if (slice.Length > 0)
            {
                yield return slice;
            }

            if (end >= text.Length)
            {
                yield break;
            }

            start = Math.Max(end - overlap, start + 1);
        }
    }
}
