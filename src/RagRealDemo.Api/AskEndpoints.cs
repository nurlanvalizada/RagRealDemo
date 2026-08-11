using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using RagRealDemo.Core.Agents;
using RagRealDemo.Core.Retrieval;

namespace RagRealDemo.Api;

/// <summary>
/// One frame of a streamed Answer. Which field is populated is told by the SSE event
/// type — "token" while the Answer is being written, "citations" once it is done.
/// </summary>
public sealed record AskEvent(string? Delta = null, IReadOnlyList<Citation>? Citations = null);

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
        await foreach (var update in agent.AskAsync(request.Question, request.ConversationId, cancellationToken))
        {
            yield return update switch
            {
                AnswerUpdate.Text text => new SseItem<AskEvent>(new AskEvent(Delta: text.Delta), "token"),
                AnswerUpdate.Citations citations => new SseItem<AskEvent>(new AskEvent(Citations: citations.Sources), "citations"),
                _ => throw new InvalidOperationException($"Unhandled answer update {update.GetType().Name}.")
            };
        }
    }
}
