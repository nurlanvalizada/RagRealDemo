using System.Text.Json;
using System.Text.Json.Serialization;

namespace RagRealDemo.Core.Tracing;

/// <summary>
/// A recording of one run of the pipeline, kept so it can be walked through afterwards.
/// A Trace is not a log: it is written to be replayed by a person who wants to understand
/// what happened, and it is complete or it is not written at all.
/// </summary>
public sealed class IngestionTraceRecord
{
    private IngestionTraceRecord()
    {
        PayloadJson = null!;
    }

    public IngestionTraceRecord(Guid documentId, IReadOnlyList<TraceStage> stages)
    {
        Id = Guid.CreateVersion7();
        DocumentId = documentId;
        CreatedAt = DateTimeOffset.UtcNow;
        PayloadJson = TraceJson.Serialize(stages);
    }

    public Guid Id { get; private set; }

    public Guid DocumentId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// The stages, as one JSON document. Stored as a payload rather than modelled tables
    /// because what is worth showing a learner changes constantly, and a schema migration
    /// per iteration would stop that changing.
    /// </summary>
    public string PayloadJson { get; private set; }

    public IReadOnlyList<TraceStage> Stages() => TraceJson.Deserialize(PayloadJson);
}

/// <summary>A recording of one question, from the words asked to the answer given.</summary>
public sealed class AskTraceRecord
{
    private AskTraceRecord()
    {
        Question = null!;
        PayloadJson = null!;
    }

    public AskTraceRecord(string question, string? conversationId, IReadOnlyList<TraceStage> stages)
    {
        Id = Guid.CreateVersion7();
        Question = question;
        ConversationId = conversationId;
        CreatedAt = DateTimeOffset.UtcNow;
        PayloadJson = TraceJson.Serialize(stages);
    }

    public Guid Id { get; private set; }

    public string Question { get; private set; }

    public string? ConversationId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string PayloadJson { get; private set; }

    public IReadOnlyList<TraceStage> Stages() => TraceJson.Deserialize(PayloadJson);
}

public static class TraceJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string Serialize(IReadOnlyList<TraceStage> stages) =>
        JsonSerializer.Serialize(stages, Options);

    public static IReadOnlyList<TraceStage> Deserialize(string payload) =>
        JsonSerializer.Deserialize<List<TraceStage>>(payload, Options) ?? [];
}
