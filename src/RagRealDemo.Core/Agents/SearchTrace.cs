using System.Diagnostics;
using RagRealDemo.Core.Retrieval;
using RagRealDemo.Core.Tracing;

namespace RagRealDemo.Core.Agents;

/// <summary>
/// Records what the Agent did during one run: the question it was given, every time it chose
/// to search, what it searched for, and everything each search considered. Scoped to the
/// async flow of a single run rather than to a DI scope, because one shared Agent instance
/// serves concurrent runs.
/// </summary>
public sealed class SearchTrace
{
    private static readonly AsyncLocal<Run?> Current = new();

    /// <summary>The question as asked, or empty outside a run.</summary>
    public string Question => Current.Value?.Question ?? "";

    /// <summary>How many times the Agent decided to search. Zero is a legitimate answer.</summary>
    public int SearchCount => Current.Value?.SearchCount ?? 0;

    /// <summary>Everything accepted so far in this run, one entry per Chunk, most relevant first.</summary>
    public IReadOnlyList<SearchHit> Hits =>
        Current.Value?.Hits
            .GroupBy(h => h.ChunkId)
            .Select(g => g.OrderBy(h => h.Distance).First())
            .OrderBy(h => h.Distance)
            .ToList()
        ?? [];

    public IReadOnlyList<TraceStage> Stages => Current.Value?.Stages ?? [];

    /// <summary>Starts recording for the current run. Dispose to stop.</summary>
    public IDisposable BeginRun(string question, string? conversationId)
    {
        var run = new Run(question);
        Current.Value = run;

        run.Stages.Add(new QuestionStage
        {
            Title = "Question",
            Explanation =
                "The question arrives as plain words. The agent has not read any document — it " +
                "cannot. Everything it is about to say has to come from passages it decides to " +
                "go and fetch.",
            Milliseconds = 0,
            Question = question,
            ConversationId = conversationId
        });

        return new Scope();
    }

    public void RecordSearch(
        string searchedFor,
        Guid? restrictedToDocument,
        IReadOnlyList<SearchCandidate> candidates,
        double maxDistance,
        int topK)
    {
        if (Current.Value is not { } run)
        {
            return;
        }

        run.SearchCount++;
        run.Hits.AddRange(candidates.Where(c => c.Accepted).Select(c => c.Hit));

        run.Stages.Add(new ToolCallStage
        {
            Title = run.SearchCount == 1 ? "Search" : $"Search again (#{run.SearchCount})",
            Explanation = run.SearchCount == 1
                ? "The agent chose to search, and chose its own wording. Compare it with the " +
                  "question: it searches with the words a document would use, not the words a " +
                  "person asked with. Every passage is scored by distance — smaller is closer in " +
                  "meaning — and anything past the threshold is dropped rather than handed over."
                : "The agent was not satisfied with what came back and searched again with " +
                  "different wording. Nobody programmed this retry; the model decided the first " +
                  "set was not enough. This is the part that makes it an agent rather than a pipeline.",
            Milliseconds = run.Lap(),
            Attempt = run.SearchCount,
            OriginalQuestion = run.Question,
            SearchedFor = searchedFor,
            RestrictedToDocument = restrictedToDocument,
            MaxDistance = maxDistance,
            TopK = topK,
            Candidates = candidates
                .Select(c => new TracedCandidate(
                    c.Hit.ChunkId,
                    c.Hit.DocumentId,
                    c.Hit.FileName,
                    c.Hit.PageNumber,
                    c.Hit.Text,
                    Math.Round(c.Hit.Distance, 4),
                    c.Accepted))
                .ToList()
        });
    }

    public void RecordAnswer(string answer, IReadOnlyList<Guid> citedChunkIds)
    {
        if (Current.Value is not { } run)
        {
            return;
        }

        run.Stages.Add(new AnswerStage
        {
            Title = "Answer",
            Explanation = run.SearchCount == 0
                ? "No search happened. The agent judged the question answerable without the " +
                  "corpus — a greeting, or a question about itself. An answer with no citations " +
                  "is not grounded in your documents, and should be read that way."
                : "The answer is written from the retrieved passages, and every claim points back " +
                  "at the passage that supports it. If the passages had said nothing useful, the " +
                  "correct answer would have been to say so rather than to fill the gap.",
            Milliseconds = run.Lap(),
            Answer = answer,
            SearchCount = run.SearchCount,
            CitedChunkIds = citedChunkIds
        });
    }

    private sealed class Run(string question)
    {
        private readonly Stopwatch _sinceLastStage = Stopwatch.StartNew();

        public string Question { get; } = question;

        public int SearchCount { get; set; }

        public List<SearchHit> Hits { get; } = [];

        public List<TraceStage> Stages { get; } = [];

        public double Lap()
        {
            var elapsed = _sinceLastStage.Elapsed.TotalMilliseconds;
            _sinceLastStage.Restart();
            return elapsed;
        }
    }

    private sealed class Scope : IDisposable
    {
        public void Dispose() => Current.Value = null;
    }
}
