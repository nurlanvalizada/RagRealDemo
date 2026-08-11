using System.ComponentModel;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RagRealDemo.Core.Configuration;
using RagRealDemo.Core.Retrieval;

namespace RagRealDemo.Core.Agents;

/// <summary>
/// The Agent's only way to reach the corpus. Exposes the Query and an optional Document
/// filter — how many Chunks come back and how close they must be stay server-owned, so
/// the Agent cannot widen its own net.
/// </summary>
public sealed class DocumentSearchTool(
    IServiceScopeFactory scopeFactory,
    SearchTrace trace,
    IOptions<RetrievalOptions> retrieval,
    ILogger<DocumentSearchTool> logger)
{
    public AIFunction Create() => AIFunctionFactory.Create(
        SearchDocumentsAsync,
        name: "search_documents",
        description: "Search the document corpus for passages relevant to a question. " +
                     "Returns verbatim passages with the document and page they came from. " +
                     "Call it more than once, with different wording, when the first result set is thin.");

    [Description("Finds passages in the corpus that relate to a question.")]
    private async Task<string> SearchDocumentsAsync(
        [Description("What to look for, in natural language. Rephrase the user's question rather than passing it verbatim when that would search better.")]
        string query,
        [Description("Optional document id to restrict the search to a single document.")]
        string? documentId = null,
        CancellationToken cancellationToken = default)
    {
        Guid? scope = Guid.TryParse(documentId, out var parsed) ? parsed : null;

        // The tool outlives any one request scope, so it opens its own to reach the database.
        using var serviceScope = scopeFactory.CreateScope();
        var search = serviceScope.ServiceProvider.GetRequiredService<ChunkSearch>();

        // Candidates rather than hits: the agent is handed only what passed the floor, but the
        // trace keeps the near-misses too, because they are what make the floor understandable.
        var candidates = await search.SearchCandidatesAsync(query, scope, cancellationToken);
        var hits = candidates.Where(c => c.Accepted).Select(c => c.Hit).ToList();

        trace.RecordSearch(query, scope, candidates, retrieval.Value.MaxDistance, retrieval.Value.TopK);

        logger.LogInformation("search_documents(\"{Query}\") returned {Count} passage(s)", query, hits.Count);

        if (hits.Count == 0)
        {
            return "No passages in the corpus were close enough to this query to be relevant.";
        }

        var builder = new StringBuilder();
        foreach (var hit in hits)
        {
            builder
                .Append("--- ").Append(hit.FileName)
                .Append(", page ").Append(hit.PageNumber)
                .Append(" (chunk ").Append(hit.ChunkId.ToString("N")[..8]).AppendLine(")")
                .AppendLine(hit.Text)
                .AppendLine();
        }

        return builder.ToString();
    }
}
