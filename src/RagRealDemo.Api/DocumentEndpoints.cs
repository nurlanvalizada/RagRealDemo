using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RagRealDemo.Core.Documents;
using RagRealDemo.Core.Ingestion;
using RagRealDemo.Core.Persistence;

namespace RagRealDemo.Api;

public static class DocumentEndpoints
{
    /// <summary>Uploads larger than this are rejected outright rather than filling the disk.</summary>
    private const long MaxUploadBytes = 64 * 1024 * 1024;

    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder routes)
    {
        var documents = routes.MapGroup("/api/documents").WithTags("Documents");

        documents.MapPost("/", UploadAsync)
            .DisableAntiforgery()
            .WithSummary("Accepts a file for ingestion. Returns immediately; ingestion happens in the background.");

        documents.MapGet("/", ListAsync)
            .WithSummary("Lists every document and where it is in ingestion.");

        documents.MapGet("/{id:guid}", GetAsync)
            .WithSummary("Reports one document's ingestion status.");

        documents.MapDelete("/{id:guid}", DeleteAsync)
            .WithSummary("Removes a document and every chunk derived from it.");

        return routes;
    }

    private static async Task<IResult> UploadAsync(
        IFormFile file,
        [FromForm] string? sourceId,
        DocumentIntake intake,
        CancellationToken cancellationToken)
    {
        if (file.Length == 0)
        {
            return TypedResults.BadRequest(new ProblemDetails { Title = "The uploaded file is empty." });
        }

        if (file.Length > MaxUploadBytes)
        {
            return TypedResults.Problem(
                title: "The uploaded file is too large.",
                detail: $"The limit is {MaxUploadBytes / (1024 * 1024)} MB.",
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        await using var stream = file.OpenReadStream();
        var result = await intake.AcceptAsync(
            stream,
            file.FileName,
            file.ContentType,
            string.IsNullOrWhiteSpace(sourceId) ? null : sourceId.Trim(),
            cancellationToken);

        var body = new IngestAccepted(result.DocumentId, result.Outcome, result.Status);

        // A duplicate is not new work, so it is not 202 — the caller gets the existing document.
        return result.Outcome == IntakeOutcome.Duplicate
            ? TypedResults.Ok(body)
            : TypedResults.Accepted($"/api/documents/{result.DocumentId}", body);
    }

    private static async Task<IResult> ListAsync(RagDbContext db, CancellationToken cancellationToken)
    {
        var documents = await db.Documents
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => new DocumentSummary(
                d.Id, d.FileName, d.ContentType, d.SourceId, d.Status, d.FailureReason,
                d.PageCount, d.Chunks.Count, d.ByteSize, d.CreatedAt, d.IngestedAt))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(documents);
    }

    private static async Task<IResult> GetAsync(Guid id, RagDbContext db, CancellationToken cancellationToken)
    {
        var document = await db.Documents
            .Where(d => d.Id == id)
            .Select(d => new DocumentSummary(
                d.Id, d.FileName, d.ContentType, d.SourceId, d.Status, d.FailureReason,
                d.PageCount, d.Chunks.Count, d.ByteSize, d.CreatedAt, d.IngestedAt))
            .FirstOrDefaultAsync(cancellationToken);

        return document is null ? TypedResults.NotFound() : TypedResults.Ok(document);
    }

    private static async Task<IResult> DeleteAsync(
        Guid id,
        RagDbContext db,
        IUploadStaging staging,
        CancellationToken cancellationToken)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        // Chunks go with it by cascade — a Chunk has no life without its Document.
        db.Documents.Remove(document);
        await db.SaveChangesAsync(cancellationToken);
        staging.Discard(id);

        return TypedResults.NoContent();
    }
}
