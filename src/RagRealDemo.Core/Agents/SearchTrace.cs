using RagRealDemo.Core.Retrieval;

namespace RagRealDemo.Core.Agents;

/// <summary>
/// Collects the Chunks the Agent actually retrieved during one run, so the Answer can
/// be shipped with Citations. Scoped to the async flow of a single run rather than to
/// a DI scope, because one shared Agent instance serves concurrent runs.
/// </summary>
public sealed class SearchTrace
{
    private static readonly AsyncLocal<List<SearchHit>?> Current = new();

    /// <summary>Starts collecting for the current run. Dispose to stop.</summary>
    public IDisposable BeginRun()
    {
        Current.Value = [];
        return new Scope();
    }

    public void Record(IEnumerable<SearchHit> hits) => Current.Value?.AddRange(hits);

    /// <summary>Everything retrieved so far in this run, one entry per Chunk, most relevant first.</summary>
    public IReadOnlyList<SearchHit> Hits =>
        Current.Value?
            .GroupBy(h => h.ChunkId)
            .Select(g => g.OrderBy(h => h.Distance).First())
            .OrderBy(h => h.Distance)
            .ToList()
        ?? [];

    private sealed class Scope : IDisposable
    {
        public void Dispose() => Current.Value = null;
    }
}
