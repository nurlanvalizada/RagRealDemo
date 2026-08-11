using System.Collections.Concurrent;
using Microsoft.Agents.AI;

namespace RagRealDemo.Core.Agents;

/// <summary>
/// Keeps one <see cref="AgentSession"/> per conversation so follow-up questions can refer
/// back ("and what about the second one?"). In memory and evicted on idle: persisting
/// sessions is a separate feature, and losing one costs a user only their history.
/// </summary>
public sealed class AgentSessionCache(TimeSpan? idleTimeout = null)
{
    private readonly ConcurrentDictionary<string, Entry> _sessions = new();
    private readonly TimeSpan _idleTimeout = idleTimeout ?? TimeSpan.FromHours(1);

    public async Task<AgentSession> GetOrCreateAsync(AIAgent agent, string? conversationId, CancellationToken cancellationToken)
    {
        // No conversation id means a one-shot question: a fresh session, kept by nobody.
        if (string.IsNullOrWhiteSpace(conversationId))
        {
            return await agent.CreateSessionAsync(cancellationToken);
        }

        Evict();

        if (_sessions.TryGetValue(conversationId, out var existing))
        {
            existing.Touch();
            return existing.Session;
        }

        var session = await agent.CreateSessionAsync(cancellationToken);
        var entry = _sessions.GetOrAdd(conversationId, _ => new Entry(session));
        entry.Touch();
        return entry.Session;
    }

    public void Forget(string conversationId) => _sessions.TryRemove(conversationId, out _);

    private void Evict()
    {
        var cutoff = DateTimeOffset.UtcNow - _idleTimeout;
        foreach (var (id, entry) in _sessions)
        {
            if (entry.LastUsed < cutoff)
            {
                _sessions.TryRemove(id, out _);
            }
        }
    }

    private sealed class Entry(AgentSession session)
    {
        public AgentSession Session { get; } = session;

        public DateTimeOffset LastUsed { get; private set; } = DateTimeOffset.UtcNow;

        public void Touch() => LastUsed = DateTimeOffset.UtcNow;
    }
}
