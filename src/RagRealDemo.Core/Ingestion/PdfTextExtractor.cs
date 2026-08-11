using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace RagRealDemo.Core.Ingestion;

/// <summary>
/// Extracts the embedded text layer of a PDF via PdfPig. A scanned PDF has no text
/// layer and yields empty pages here — the emptiness is caught upstream by the
/// minimum-characters guard rather than silently ingested.
/// </summary>
public sealed class PdfTextExtractor : ITextExtractor
{
    public bool CanHandle(string contentType, string fileName) =>
        contentType.Contains("pdf", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<ExtractedPage> Extract(Stream content)
    {
        using var buffer = new MemoryStream();
        content.CopyTo(buffer);

        using var pdf = PdfDocument.Open(buffer.ToArray());

        var pages = new List<ExtractedPage>();
        foreach (var page in pdf.GetPages())
        {
            // ContentOrderTextExtractor reconstructs reading order; page.Text returns
            // glyphs in drawing order, which scrambles multi-column layouts.
            var text = ContentOrderTextExtractor.GetText(page) ?? string.Empty;
            pages.Add(new ExtractedPage(page.Number, text.Trim()));
        }

        return pages;
    }
}

/// <summary>Handles Markdown and plain text, which arrive as a single unpaginated page.</summary>
public sealed class PlainTextExtractor : ITextExtractor
{
    private static readonly string[] Extensions = [".txt", ".md", ".markdown"];

    public bool CanHandle(string contentType, string fileName) =>
        contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
        || Extensions.Any(e => fileName.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<ExtractedPage> Extract(Stream content)
    {
        using var reader = new StreamReader(content, leaveOpen: true);
        return [new ExtractedPage(1, reader.ReadToEnd().Trim())];
    }
}
