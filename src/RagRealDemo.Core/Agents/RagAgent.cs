using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using Microsoft.Agents.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RagRealDemo.Core.Persistence;
using RagRealDemo.Core.Retrieval;
using RagRealDemo.Core.Tracing;

namespace RagRealDemo.Core.Agents;

/// <summary>One piece of a streamed Answer: prose, a recorded step, the Citations, or a failure.</summary>
public abstract record AnswerUpdate
{
    public sealed record Text(string Delta) : AnswerUpdate;

    public sealed record Citations(IReadOnlyList<Citation> Sources) : AnswerUpdate;

    /// <summary>A step of the run, emitted as it happens so a watcher sees the agent think.</summary>
    public sealed record Stage(TraceStage Recorded) : AnswerUpdate;

    /// <summary>The run failed partway through. Prose already streamed stays on screen.</summary>
    public sealed record Failed(string Message) : AnswerUpdate;
}

/// <summary>The link from an Answer back to the Chunk that supports it.</summary>
public sealed record Citation(Guid DocumentId, string FileName, int PageNumber, string Excerpt, double Distance);

/// <summary>
/// Answers Queries against the corpus. The Agent decides whether to Search and how often;
/// this type only wires the run up, streams it out, attaches the Citations that the run's
/// searches produced, and keeps the recording.
/// </summary>
public sealed class RagAgent(
    AIAgent agent,
    AgentSessionCache sessions,
    SearchTrace trace,
    IServiceScopeFactory scopeFactory,
    ILogger<RagAgent> logger)
{
    private const int ExcerptLength = 400;

    /// <summary>
    /// Runs the agent and streams the result.
    /// </summary>
    /// <remarks>
    /// The run happens in a worker task feeding a channel rather than directly in this
    /// iterator, and that is not a style choice. <see cref="SearchTrace"/> keeps its per-run
    /// state in an <see cref="AsyncLocal{T}"/>, and an async iterator restores the execution
    /// context every time it yields — so a value set here would be silently discarded at the
    /// first token, taking every recorded search and every citation with it. Inside one
    /// uninterrupted task the value survives for the whole run, including the tool calls the
    /// framework makes on our behalf.
    /// </remarks>
    public async IAsyncEnumerable<AnswerUpdate> AskAsync(
        string question,
        string? conversationId,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var session = await sessions.GetOrCreateAsync(agent, conversationId, cancellationToken);
        var updates = Channel.CreateUnbounded<AnswerUpdate>(new UnboundedChannelOptions { SingleWriter = true });

        var run = Task.Run(() => RunAsync(question, conversationId, session, updates.Writer, cancellationToken), cancellationToken);

        await foreach (var update in updates.Reader.ReadAllAsync(cancellationToken))
        {
            yield return update;
        }

        await run;
    }

    private async Task RunAsync(
        string question,
        string? conversationId,
        AgentSession session,
        ChannelWriter<AnswerUpdate> updates,
        CancellationToken cancellationToken)
    {
        using var _ = trace.BeginRun(question, conversationId);
        var answer = new StringBuilder();
        var emittedStages = 0;

        try
        {
            // The Question stage is already recorded; everything after it appears as the agent
            // works, which is what lets a watcher see a second search happen in real time.
            EmitStages(updates, ref emittedStages);

            await foreach (var update in agent.RunStreamingAsync(question, session, cancellationToken: cancellationToken))
            {
                // Stages are recorded by the tool from inside the agent's own loop, so they
                // are drained between tokens rather than emitted where they are created.
                EmitStages(updates, ref emittedStages);

                var text = update.Text;
                if (!string.IsNullOrEmpty(text))
                {
                    answer.Append(text);
                    updates.TryWrite(new AnswerUpdate.Text(text));
                }
            }

            EmitStages(updates, ref emittedStages);

            // Only once the run is over is it known which passages the agent actually pulled,
            // across however many searches it decided to make.
            var hits = trace.Hits;
            trace.RecordAnswer(answer.ToString(), hits.Select(h => h.ChunkId).ToList());

            EmitStages(updates, ref emittedStages);
            updates.TryWrite(new AnswerUpdate.Citations(hits.Select(ToCitation).ToList()));

            await SaveTraceAsync(question, conversationId, trace.Stages, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            updates.TryWrite(new AnswerUpdate.Failed(ex.Message));
        }
        finally
        {
            updates.TryComplete();
        }
    }

    private void EmitStages(ChannelWriter<AnswerUpdate> updates, ref int emitted)
    {
        var stages = trace.Stages;
        while (emitted < stages.Count)
        {
            updates.TryWrite(new AnswerUpdate.Stage(stages[emitted++]));
        }
    }

    private async Task SaveTraceAsync(
        string question,
        string? conversationId,
        IReadOnlyList<TraceStage> stages,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<RagDbContext>();

            db.AskTraces.Add(new AskTraceRecord(question, conversationId, stages));
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // The recording is for teaching; losing one must never cost the user their answer,
            // which by this point has already been streamed to them in full.
            logger.LogWarning(ex, "Could not persist the trace for a question");
        }
    }

    private static Citation ToCitation(SearchHit hit) => new(
        hit.DocumentId,
        hit.FileName,
        hit.PageNumber,
        hit.Text.Length <= ExcerptLength ? hit.Text : hit.Text[..ExcerptLength] + "…",
        Math.Round(hit.Distance, 4));
}
