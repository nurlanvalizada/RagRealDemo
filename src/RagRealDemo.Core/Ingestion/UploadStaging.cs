using System.Security.Cryptography;

namespace RagRealDemo.Core.Ingestion;

/// <summary>Result of staging an upload, before it is known which Document the bytes belong to.</summary>
public readonly record struct StagedUpload(Guid StagingId, string ContentHash, long ByteSize);

/// <summary>
/// Holds uploaded bytes between the request that accepts them and the worker that
/// ingests them. Ingestion is asynchronous, so the bytes have to outlive the request
/// without being held in memory or in the database.
/// </summary>
public interface IUploadStaging
{
    /// <summary>Streams the upload to storage, fingerprinting it in the same pass.</summary>
    Task<StagedUpload> StageAsync(Stream content, CancellationToken cancellationToken);

    /// <summary>Re-keys staged bytes onto the Document that turned out to own them.</summary>
    void Promote(Guid stagingId, Guid documentId);

    Stream Open(Guid documentId);

    void Discard(Guid id);
}

public sealed class FileSystemUploadStaging : IUploadStaging
{
    private readonly string _root;

    public FileSystemUploadStaging(string? root = null)
    {
        _root = root ?? Path.Combine(Path.GetTempPath(), "ragrealdemo-uploads");
        Directory.CreateDirectory(_root);
    }

    public async Task<StagedUpload> StageAsync(Stream content, CancellationToken cancellationToken)
    {
        var stagingId = Guid.CreateVersion7();

        using var sha = SHA256.Create();
        long size = 0;

        await using (var file = File.Create(PathFor(stagingId)))
        {
            var buffer = new byte[81920];
            int read;
            while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
            {
                sha.TransformBlock(buffer, 0, read, null, 0);
                await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                size += read;
            }
        }

        sha.TransformFinalBlock([], 0, 0);
        var hash = Convert.ToHexStringLower(sha.Hash!);

        return new StagedUpload(stagingId, hash, size);
    }

    public void Promote(Guid stagingId, Guid documentId)
    {
        if (stagingId == documentId)
        {
            return;
        }

        File.Move(PathFor(stagingId), PathFor(documentId), overwrite: true);
    }

    public Stream Open(Guid documentId) => File.OpenRead(PathFor(documentId));

    public void Discard(Guid id)
    {
        var path = PathFor(id);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private string PathFor(Guid id) => Path.Combine(_root, $"{id:N}.bin");
}
