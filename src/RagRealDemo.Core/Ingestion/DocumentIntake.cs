using Microsoft.EntityFrameworkCore;
using RagRealDemo.Core.Documents;
using RagRealDemo.Core.Persistence;

namespace RagRealDemo.Core.Ingestion;

/// <summary>How an accepted upload related to what was already in the corpus.</summary>
public enum IntakeOutcome
{
    /// <summary>A file the corpus had not seen. Queued for ingestion.</summary>
    Accepted,

    /// <summary>Byte-identical to a Document already held. Nothing was queued.</summary>
    Duplicate,

    /// <summary>A new revision of an existing Source Id. The previous revision's chunks are dropped.</summary>
    Replaced
}

public readonly record struct IntakeResult(Guid DocumentId, IntakeOutcome Outcome, IngestionStatus Status);

/// <summary>
/// Accepts an upload and decides what it is: a new Document, a re-upload of one the
/// corpus already holds, or a new revision of one. Deciding this at the door is what
/// keeps duplicate chunks out of Search.
/// </summary>
public sealed class DocumentIntake(RagDbContext db, IUploadStaging staging, IngestionQueue queue)
{
    public async Task<IntakeResult> AcceptAsync(
        Stream content,
        string fileName,
        string contentType,
        string? sourceId,
        CancellationToken cancellationToken)
    {
        var staged = await staging.StageAsync(content, cancellationToken);

        var byHash = await db.Documents.FirstOrDefaultAsync(d => d.ContentHash == staged.ContentHash, cancellationToken);
        if (byHash is not null)
        {
            // The same bytes are already in the corpus. Re-ingesting them would only
            // duplicate chunks, so the upload is acknowledged and thrown away.
            staging.Discard(staged.StagingId);
            return new IntakeResult(byHash.Id, IntakeOutcome.Duplicate, byHash.Status);
        }

        Document document;
        IntakeOutcome outcome;

        var bySource = sourceId is null
            ? null
            : await db.Documents.Include(d => d.Chunks).FirstOrDefaultAsync(d => d.SourceId == sourceId, cancellationToken);

        if (bySource is not null)
        {
            bySource.ResetForReingestion(fileName, contentType, staged.ContentHash, staged.ByteSize);
            document = bySource;
            outcome = IntakeOutcome.Replaced;
        }
        else
        {
            document = Document.Accept(fileName, contentType, staged.ContentHash, staged.ByteSize, sourceId);
            db.Documents.Add(document);
            outcome = IntakeOutcome.Accepted;
        }

        await db.SaveChangesAsync(cancellationToken);

        staging.Promote(staged.StagingId, document.Id);
        await queue.EnqueueAsync(new IngestionRequest(document.Id, outcome), cancellationToken);

        return new IntakeResult(document.Id, outcome, document.Status);
    }
}
