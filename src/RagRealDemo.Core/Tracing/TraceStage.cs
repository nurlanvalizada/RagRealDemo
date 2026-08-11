using System.Text.Json.Serialization;

namespace RagRealDemo.Core.Tracing;

/// <summary>
/// One step of a recorded run, in the order it happened. A Stage is written for a learner,
/// not for an operator: alongside the numbers it carries a plain-language <see cref="Explanation"/>
/// of what just happened and why the pipeline does it that way.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(FingerprintStage), "fingerprint")]
[JsonDerivedType(typeof(ExtractionStage), "extraction")]
[JsonDerivedType(typeof(ChunkingStage), "chunking")]
[JsonDerivedType(typeof(EmbeddingStage), "embedding")]
[JsonDerivedType(typeof(StorageStage), "storage")]
[JsonDerivedType(typeof(QuestionStage), "question")]
[JsonDerivedType(typeof(ToolCallStage), "toolcall")]
[JsonDerivedType(typeof(AnswerStage), "answer")]
public abstract record TraceStage
{
    /// <summary>Short heading, e.g. "Chunking".</summary>
    public required string Title { get; init; }

    /// <summary>What happened here, in a sentence or two a newcomer can follow.</summary>
    public required string Explanation { get; init; }

    public required double Milliseconds { get; init; }
}

/// <summary>Deciding whether these bytes are new, a re-upload, or a new revision.</summary>
public sealed record FingerprintStage : TraceStage
{
    public required string ContentHash { get; init; }

    public required long ByteSize { get; init; }

    public required string Outcome { get; init; }

    public string? SourceId { get; init; }
}

/// <summary>Recovering text from the uploaded format, and judging whether there was any.</summary>
public sealed record ExtractionStage : TraceStage
{
    public required string Extractor { get; init; }

    /// <summary>The recovered text, per page. This is the surface the chunk map is drawn over.</summary>
    public required IReadOnlyList<TracedPage> Pages { get; init; }

    public required int TotalCharacters { get; init; }

    public required int MinimumRequired { get; init; }

    public required bool HasTextLayer { get; init; }
}

public sealed record TracedPage(int PageNumber, string Text);

/// <summary>Where the chunk boundaries landed, as offsets into each page.</summary>
public sealed record ChunkingStage : TraceStage
{
    public required int MaxCharacters { get; init; }

    public required int OverlapCharacters { get; init; }

    public required IReadOnlyList<TracedChunk> Chunks { get; init; }
}

public sealed record TracedChunk(int Ordinal, int PageNumber, int Start, int Length, int OverlapLength, string Text);

/// <summary>Turning chunks into vectors.</summary>
public sealed record EmbeddingStage : TraceStage
{
    public required string Model { get; init; }

    public required int Dimensions { get; init; }

    public required int BatchSize { get; init; }

    public required int BatchCount { get; init; }

    public required int ChunkCount { get; init; }

    /// <summary>The opening values of the first chunk's vector, so a vector stops being an abstraction.</summary>
    public required IReadOnlyList<float> SampleVector { get; init; }

    public required string SampleChunkText { get; init; }
}

/// <summary>The document becoming searchable.</summary>
public sealed record StorageStage : TraceStage
{
    public required int ChunkCount { get; init; }

    public required int PageCount { get; init; }

    public required string Status { get; init; }

    public string? FailureReason { get; init; }
}

/// <summary>The question as the user asked it, before the agent touched it.</summary>
public sealed record QuestionStage : TraceStage
{
    public required string Question { get; init; }

    public string? ConversationId { get; init; }
}

/// <summary>
/// One decision by the agent to search, and what came back. Several of these in one trace is
/// the whole point: it is the visible evidence that the agent chose to look again.
/// </summary>
public sealed record ToolCallStage : TraceStage
{
    public required int Attempt { get; init; }

    /// <summary>The question the user asked.</summary>
    public required string OriginalQuestion { get; init; }

    /// <summary>What the agent decided to search for instead. The difference is the lesson.</summary>
    public required string SearchedFor { get; init; }

    public Guid? RestrictedToDocument { get; init; }

    public required double MaxDistance { get; init; }

    public required int TopK { get; init; }

    /// <summary>Every candidate considered, accepted and rejected alike, nearest first.</summary>
    public required IReadOnlyList<TracedCandidate> Candidates { get; init; }
}

public sealed record TracedCandidate(
    Guid ChunkId,
    Guid DocumentId,
    string FileName,
    int PageNumber,
    string Text,
    double Distance,
    bool Accepted);

/// <summary>The composed answer and the chunks it was grounded in.</summary>
public sealed record AnswerStage : TraceStage
{
    public required string Answer { get; init; }

    public required int SearchCount { get; init; }

    public required IReadOnlyList<Guid> CitedChunkIds { get; init; }
}
