using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using RagRealDemo.Core.Agents;
using RagRealDemo.Core.Retrieval;
using RagRealDemo.Core.Tracing;

namespace RagRealDemo.Api;

/// <summary>
/// One frame of a streamed Answer. Which field is populated is told by the SSE event
/// type — "token" while the Answer is being written, "citations" once it is done.
/// </summary>
public sealed record AskEvent(
    string? Delta = null,
    IReadOnlyList<Citation>? Citations = null,
    string? Error = null,
    TraceStage? Stage = null);

public static class AskEndpoints
{
    public static IEndpointRouteBuilder MapAskEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/api/search", SearchAsync)
            .WithTags("Search")
            .WithSummary("Returns the passages closest to a query. Evidence only — no answer, no model call beyond embedding.");

        routes.MapPost("/api/ask", Ask)
            .WithTags("Search")
            .WithSummary("Streams an agent-composed answer as server-sent events, followed by its citations.");

        return routes;
    }

    private static async Task<IResult> SearchAsync(
        SearchRequest request,
        ChunkSearch search,
        CancellationToken cancellationToken)
    {
        var hits = await search.SearchAsync(request.Query, request.DocumentId, cancellationToken);

        return TypedResults.Ok(hits
            .Select(h => new SearchResponse(h.ChunkId, h.DocumentId, h.FileName, h.PageNumber, h.Text, Math.Round(h.Distance, 4)))
            .ToList());
    }

    private static IResult Ask(AskRequest request, RagAgent agent, CancellationToken cancellationToken) =>
        TypedResults.ServerSentEvents(Stream(request, agent, cancellationToken));

    private static async IAsyncEnumerable<SseItem<AskEvent>> Stream(
        AskRequest request,
        RagAgent agent,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Enumerated by hand rather than with await foreach: once the SSE headers are on the
        // wire the response can no longer become a 500, so a failure mid-stream would reach
        // the browser as nothing but a truncated answer. It is emitted as an event instead.
        await using var updates = agent
            .AskAsync(request.Question, request.ConversationId, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            AnswerUpdate? current;
            string? failure = null;

            try
            {
                current = await updates.MoveNextAsync() ? updates.Current : null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // C# forbids yielding from a catch block, so the message is carried out of it.
                current = null;
                failure = ex.Message;
            }

            if (failure is not null)
            {
                yield return new SseItem<AskEvent>(new AskEvent(Error: failure), "error");
                break;
            }

            if (current is null)
            {
                break;
            }

            yield return current switch
            {
                AnswerUpdate.Text text => new SseItem<AskEvent>(new AskEvent(Delta: text.Delta), "token"),
                AnswerUpdate.Citations citations => new SseItem<AskEvent>(new AskEvent(Citations: citations.Sources), "citations"),
                AnswerUpdate.Stage stage => new SseItem<AskEvent>(new AskEvent(Stage: stage.Recorded), "stage"),
                _ => throw new InvalidOperationException($"Unhandled answer update {current.GetType().Name}.")
            };
        }
    }
}
