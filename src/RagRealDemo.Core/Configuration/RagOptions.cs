namespace RagRealDemo.Core.Configuration;

public sealed class OpenAIOptions
{
    public const string SectionName = "OpenAI";

    /// <summary>Never read from appsettings.json — user-secrets in development, environment variable otherwise.</summary>
    public string ApiKey { get; set; } = "";

    public string ChatModel { get; set; } = "gpt-5-nano";

    /// <summary>
    /// Must produce <see cref="EmbeddingOptions.Dimensions"/>-wide vectors. Changing this
    /// without a migration and full re-embed silently corrupts Search — see ADR-0001.
    /// </summary>
    public string EmbeddingModel { get; set; } = "text-embedding-3-small";
}

public sealed class ChunkingOptions
{
    public const string SectionName = "Chunking";

    /// <summary>Target characters per chunk. Chunks never straddle a page boundary regardless.</summary>
    public int MaxCharacters { get; set; } = 1000;

    /// <summary>Characters of trailing context repeated at the start of the next chunk.</summary>
    public int OverlapCharacters { get; set; } = 150;

    /// <summary>
    /// Below this many extracted characters a file is treated as having no text layer —
    /// almost always a scanned PDF, which would otherwise ingest "successfully" with nothing in it.
    /// </summary>
    public int MinimumExtractedCharacters { get; set; } = 100;
}

public sealed class EmbeddingOptions
{
    public const string SectionName = "Embedding";

    /// <summary>Fixed by the pgvector column width. See ADR-0001.</summary>
    public const int Dimensions = 1536;

    /// <summary>Chunks per embedding request. Batching keeps ingestion to a handful of calls.</summary>
    public int BatchSize { get; set; } = 50;
}

public sealed class RetrievalOptions
{
    public const string SectionName = "Retrieval";

    /// <summary>Chunks returned per search. Server-owned: the agent chooses what to search for, not how much.</summary>
    public int TopK { get; set; } = 8;

    /// <summary>
    /// Cosine distance above which a chunk is considered irrelevant and dropped.
    /// This is what lets the agent say "not in the corpus" instead of confabulating.
    /// </summary>
    /// <remarks>
    /// Measured against text-embedding-3-small: passages that genuinely answer a short
    /// question land between 0.55 and 0.79, while questions the corpus knows nothing about
    /// land at 0.88 and above. 0.80 sits in the gap. An earlier default of 0.6 was inside
    /// the relevant band and silently discarded correct answers.
    /// </remarks>
    public double MaxDistance { get; set; } = 0.80;
}
