using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using RagRealDemo.Core.Analysis;
using RagRealDemo.Core.Documents;
using RagRealDemo.Core.Persistence;
using RagRealDemo.Core.Tracing;

namespace RagRealDemo.Api;

public sealed record TraceSummary(Guid Id, string Kind, string Title, DateTimeOffset CreatedAt, int StageCount);

public sealed record TraceDetail(Guid Id, string Kind, string Title, DateTimeOffset CreatedAt, IReadOnlyList<TraceStage> Stages);

public sealed record ProjectedPoint(Guid ChunkId, string FileName, int PageNumber, string Text, double X, double Y);

public sealed record Projection(
    IReadOnlyList<ProjectedPoint> Points,
    ProjectedPoint? Query,
    double FirstShare,
    double SecondShare,
    string Caveat);

public static class LearnEndpoints
{
    public static IEndpointRouteBuilder MapLearnEndpoints(this IEndpointRouteBuilder routes)
    {
        var learn = routes.MapGroup("/api/learn").WithTags("Learn");

        learn.MapGet("/traces", ListAsync)
            .WithSummary("Every recorded run, newest first.");

        learn.MapGet("/traces/ingestion/{documentId:guid}", GetIngestionAsync)
            .WithSummary("The recording of one document's ingestion.");

        learn.MapGet("/traces/ask/{id:guid}", GetAskAsync)
            .WithSummary("The recording of one question.");

        learn.MapGet("/projection", ProjectAsync)
            .WithSummary("Chunk embeddings flattened to two dimensions. Lossy by construction.");

        routes.MapGet("/api/documents/{id:guid}/trace/stream", Watch)
            .WithTags("Learn")
            .WithSummary("Streams an ingestion's stages as they happen, for the first viewing.");

        return routes;
    }

    private static async Task<IResult> ListAsync(RagDbContext db, CancellationToken cancellationToken)
    {
        var ingestions = await db.IngestionTraces
            .Join(db.Documents, t => t.DocumentId, d => d.Id, (t, d) => new { t, d.FileName })
            .OrderByDescending(x => x.t.CreatedAt)
            .Select(x => new TraceSummary(x.t.DocumentId, "ingestion", x.FileName, x.t.CreatedAt, 0))
            .ToListAsync(cancellationToken);

        var asks = await db.AskTraces
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new TraceSummary(t.Id, "ask", t.Question, t.CreatedAt, 0))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(ingestions.Concat(asks).OrderByDescending(t => t.CreatedAt).ToList());
    }

    private static async Task<IResult> GetIngestionAsync(Guid documentId, RagDbContext db, CancellationToken cancellationToken)
    {
        var record = await db.IngestionTraces
            .Where(t => t.DocumentId == documentId)
            .OrderByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (record is null)
        {
            return TypedResults.NotFound();
        }

        var fileName = await db.Documents
            .Where(d => d.Id == documentId)
            .Select(d => d.FileName)
            .FirstOrDefaultAsync(cancellationToken) ?? "document";

        return TypedResults.Ok(new TraceDetail(documentId, "ingestion", fileName, record.CreatedAt, record.Stages()));
    }

    private static async Task<IResult> GetAskAsync(Guid id, RagDbContext db, CancellationToken cancellationToken)
    {
        var record = await db.AskTraces.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

        return record is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(new TraceDetail(record.Id, "ask", record.Question, record.CreatedAt, record.Stages()));
    }

    private static async Task<IResult> ProjectAsync(
        Guid? documentId,
        string? query,
        RagDbContext db,
        IEmbeddingGenerator<string, Embedding<float>> embeddings,
        CancellationToken cancellationToken)
    {
        var chunks = await db.Chunks
            .Join(
                db.Documents.Where(d => d.Status == IngestionStatus.Ready),
                c => c.DocumentId,
                d => d.Id,
                (c, d) => new { c.Id, c.PageNumber, c.Text, c.Embedding, d.FileName, DocumentId = d.Id })
            .Where(x => documentId == null || x.DocumentId == documentId)
            .ToListAsync(cancellationToken);

        if (chunks.Count < 2)
        {
            return TypedResults.Ok(new Projection([], null, 0, 0, NotEnoughData));
        }

        var basis = PrincipalComponents.Compute(chunks.Select(c => c.Embedding.Memory.ToArray()).ToList());
        if (basis is null)
        {
            return TypedResults.Ok(new Projection([], null, 0, 0, NotEnoughData));
        }

        var points = chunks
            .Select(c =>
            {
                var (x, y) = basis.Project(c.Embedding.Memory.Span.ToArray());
                return new ProjectedPoint(c.Id, c.FileName, c.PageNumber, c.Text, x, y);
            })
            .ToList();

        ProjectedPoint? projectedQuery = null;
        if (!string.IsNullOrWhiteSpace(query))
        {
            var generated = await embeddings.GenerateAsync([query], cancellationToken: cancellationToken);
            var (x, y) = basis.Project(generated[0].Vector.ToArray());
            projectedQuery = new ProjectedPoint(Guid.Empty, "your question", 0, query, x, y);
        }

        return TypedResults.Ok(new Projection(points, projectedQuery, basis.FirstShare, basis.SecondShare, Caveat));
    }

    private static IResult Watch(Guid id, LiveTraceBus bus, CancellationToken cancellationToken) =>
        TypedResults.ServerSentEvents(Stream(id, bus, cancellationToken), "stage");

    private static async IAsyncEnumerable<TraceStage> Stream(
        Guid documentId,
        LiveTraceBus bus,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var stage in bus.WatchAsync(documentId, cancellationToken))
        {
            yield return stage;
        }
    }

    private const string Caveat =
        "This picture is 1536 dimensions squashed into 2, so most of the difference between " +
        "these passages has been thrown away to draw it. Points that look close together are " +
        "not necessarily close in meaning. Trust the distances, not the picture.";

    private const string NotEnoughData =
        "At least two chunks are needed before there is any variation to project.";
}
