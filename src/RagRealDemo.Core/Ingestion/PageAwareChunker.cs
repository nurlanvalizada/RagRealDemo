using Microsoft.Extensions.Options;
using RagRealDemo.Core.Configuration;

namespace RagRealDemo.Core.Ingestion;

/// <summary>
/// A chunk, and where it came from. <see cref="Start"/> and <see cref="Length"/> index into
/// the page's extracted text, so <c>page.Text.Substring(Start, Length)</c> is exactly
/// <see cref="Text"/> — which is what lets a chunk be drawn over the page it came from.
/// </summary>
/// <param name="OverlapLength">
/// How many leading characters are repeated from the preceding chunk. The first chunk on a
/// page has none.
/// </param>
public readonly record struct TextChunk(int PageNumber, string Text, int Start, int Length, int OverlapLength)
{
    /// <summary>One past the last character this chunk covers.</summary>
    public int End => Start + Length;

    /// <summary>Where this chunk's own content begins, past any repeated overlap.</summary>
    public int CoreStart => Start + OverlapLength;
}

/// <summary>
/// Splits extracted pages into retrievable chunks. A chunk never straddles a page
/// boundary, so every chunk carries exactly one page number — which is what makes
/// a Citation possible.
/// </summary>
public sealed class PageAwareChunker(IOptions<ChunkingOptions> options)
{
    private static readonly char[] SentenceEnds = ['.', '!', '?', '\n'];

    private readonly ChunkingOptions _options = options.Value;

    public IReadOnlyList<TextChunk> Chunk(IEnumerable<ExtractedPage> pages)
    {
        var chunks = new List<TextChunk>();

        foreach (var page in pages)
        {
            chunks.AddRange(SplitPage(page.PageNumber, page.Text));
        }

        return chunks;
    }

    private IEnumerable<TextChunk> SplitPage(int pageNumber, string pageText)
    {
        if (string.IsNullOrWhiteSpace(pageText))
        {
            yield break;
        }

        var max = _options.MaxCharacters;
        var overlap = Math.Min(_options.OverlapCharacters, max / 2);

        // Chunks are described as spans of the original page rather than as assembled
        // strings. Everything downstream — the overlap, the visualisation — then falls out
        // of arithmetic on offsets, and a chunk stays a verbatim slice of its page.
        var cores = new List<(int Start, int End)>();
        (int Start, int End)? pack = null;

        foreach (var paragraph in ParagraphSpans(pageText))
        {
            if (paragraph.End - paragraph.Start > max)
            {
                if (pack is { } pending)
                {
                    cores.Add(pending);
                    pack = null;
                }

                cores.AddRange(SliceSpan(pageText, paragraph.Start, paragraph.End, max));
                continue;
            }

            // Measured from the pack's start so the separators between paragraphs count
            // toward the budget, because they are part of the text that gets embedded.
            if (pack is { } open && paragraph.End - open.Start > max)
            {
                cores.Add(open);
                pack = null;
            }

            pack = pack is { } current
                ? (current.Start, paragraph.End)
                : (paragraph.Start, paragraph.End);
        }

        if (pack is { } last)
        {
            cores.Add(last);
        }

        for (var i = 0; i < cores.Count; i++)
        {
            var (coreStart, coreEnd) = cores[i];

            // Overlap is simply the text immediately preceding this chunk. Taking it from
            // the page rather than copying the previous chunk's tail is what keeps every
            // chunk a contiguous slice.
            var start = i == 0 ? coreStart : Math.Max(0, coreStart - overlap);

            yield return new TextChunk(
                pageNumber,
                pageText[start..coreEnd],
                start,
                coreEnd - start,
                coreStart - start);
        }
    }

    /// <summary>Paragraph spans, trimmed and with empties dropped, as offsets into the page.</summary>
    private static IEnumerable<(int Start, int End)> ParagraphSpans(string text)
    {
        var position = 0;

        while (position < text.Length)
        {
            var (breakStart, resume) = NextParagraphBreak(text, position);

            if (Trim(text, position, breakStart) is { } span)
            {
                yield return span;
            }

            if (resume < 0)
            {
                yield break;
            }

            position = resume;
        }
    }

    /// <summary>
    /// Finds the next blank line. Matched by scanning rather than by searching for "\n\n",
    /// because a CRLF blank line is "\r\n\r\n" and contains no such substring — PDFs and
    /// Windows-authored text both produce them.
    /// </summary>
    private static (int BreakStart, int Resume) NextParagraphBreak(string text, int from)
    {
        for (var i = from; i < text.Length; i++)
        {
            if (text[i] != '\n')
            {
                continue;
            }

            var next = i + 1;
            if (next < text.Length && text[next] == '\r')
            {
                next++;
            }

            if (next < text.Length && text[next] == '\n')
            {
                return (i, next + 1);
            }
        }

        return (text.Length, -1);
    }

    /// <summary>
    /// Last resort for a paragraph that exceeds the budget on its own: cut it into
    /// contiguous spans, preferring to cut at a sentence end.
    /// </summary>
    private static IEnumerable<(int Start, int End)> SliceSpan(string text, int spanStart, int spanEnd, int max)
    {
        var start = spanStart;

        while (start < spanEnd)
        {
            var end = Math.Min(start + max, spanEnd);

            if (end < spanEnd)
            {
                var window = Math.Min(end - start, 200);
                var breakPoint = text.LastIndexOfAny(SentenceEnds, end - 1, window);
                if (breakPoint > start)
                {
                    end = breakPoint + 1;
                }
            }

            if (Trim(text, start, end) is { } span)
            {
                yield return span;
            }

            start = end;
        }
    }

    /// <summary>Narrows a span past surrounding whitespace, or null if nothing is left.</summary>
    private static (int Start, int End)? Trim(string text, int start, int end)
    {
        while (start < end && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(text[end - 1]))
        {
            end--;
        }

        return end > start ? (start, end) : null;
    }
}
