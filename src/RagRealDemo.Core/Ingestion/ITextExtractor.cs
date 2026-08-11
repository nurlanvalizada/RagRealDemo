namespace RagRealDemo.Core.Ingestion;

/// <summary>One page of recovered text, numbered from 1. Plain-text sources yield a single page.</summary>
public readonly record struct ExtractedPage(int PageNumber, string Text);

/// <summary>
/// Recovers a Document's text from its uploaded format. Implementations return pages
/// rather than one blob so that chunks can carry a page number to cite.
/// </summary>
public interface ITextExtractor
{
    bool CanHandle(string contentType, string fileName);

    IReadOnlyList<ExtractedPage> Extract(Stream content);
}

/// <summary>Thrown when a file has no recoverable text layer — almost always a scanned PDF.</summary>
public sealed class NoExtractableTextException(string message) : Exception(message);

/// <summary>Thrown when no registered extractor understands the uploaded format.</summary>
public sealed class UnsupportedContentException(string message) : Exception(message);
