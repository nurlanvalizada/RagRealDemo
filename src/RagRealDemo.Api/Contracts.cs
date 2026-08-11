using RagRealDemo.Core.Documents;
using RagRealDemo.Core.Ingestion;

namespace RagRealDemo.Api;

/// <summary>What the caller gets back when an upload is accepted.</summary>
public sealed record IngestAccepted(Guid DocumentId, IntakeOutcome Outcome, IngestionStatus Status);

public sealed record DocumentSummary(
    Guid Id,
    string FileName,
    string ContentType,
    string? SourceId,
    IngestionStatus Status,
    string? FailureReason,
    int PageCount,
    int ChunkCount,
    long ByteSize,
    DateTimeOffset CreatedAt,
    DateTimeOffset? IngestedAt);

/// <summary>A raw retrieval result: evidence, deliberately without an answer attached.</summary>
public sealed record SearchResponse(Guid ChunkId, Guid DocumentId, string FileName, int PageNumber, string Text, double Distance);

public sealed record SearchRequest(string Query, Guid? DocumentId);

public sealed record AskRequest(string Question, string? ConversationId);
