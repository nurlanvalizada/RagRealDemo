using System.Runtime.CompilerServices;
using Microsoft.Agents.AI;
using RagRealDemo.Core.Retrieval;

namespace RagRealDemo.Core.Agents;

/// <summary>One piece of a streamed Answer: either prose, or the Citations backing it.</summary>
public abstract record AnswerUpdate
{
    public sealed record Text(string Delta) : AnswerUpdate;

    public sealed record Citations(IReadOnlyList<Citation> Sources) : AnswerUpdate;

    /// <summary>The run failed partway through. Prose already streamed stays on screen.</summary>
    public sealed record Failed(string Message) : AnswerUpdate;
}

/// <summary>The link from an Answer back to the Chunk that supports it.</summary>
public sealed record Citation(Guid DocumentId, string FileName, int PageNumber, string Excerpt, double Distance);

/// <summary>
/// Answers Queries against the corpus. The Agent decides whether to Search and how often;
/// this type only wires the run up, streams it out, and attaches the Citations that the
/// run's searches produced.
/// </summary>
public sealed class RagAgent(AIAgent agent, AgentSessionCache sessions, SearchTrace trace)
{
    private const int ExcerptLength = 400;

    public async IAsyncEnumerable<AnswerUpdate> AskAsync(
        string question,
        string? conversationId,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var session = await sessions.GetOrCreateAsync(agent, conversationId, cancellationToken);

        using var _ = trace.BeginRun();

        await foreach (var update in agent.RunStreamingAsync(question, session, cancellationToken: cancellationToken))
        {
            var text = update.Text;
            if (!string.IsNullOrEmpty(text))
            {
                yield return new AnswerUpdate.Text(text);
            }
        }

        // Emitted last: only once the run is over is it known which passages the agent
        // actually pulled, across however many searches it decided to make.
        yield return new AnswerUpdate.Citations(trace.Hits.Select(ToCitation).ToList());
    }

    private static Citation ToCitation(SearchHit hit) => new(
        hit.DocumentId,
        hit.FileName,
        hit.PageNumber,
        hit.Text.Length <= ExcerptLength ? hit.Text : hit.Text[..ExcerptLength] + "…",
        Math.Round(hit.Distance, 4));
}
