using Microsoft.Extensions.AI;
using RagRealDemo.Core.Configuration;

namespace RagRealDemo.Tests;

/// <summary>
/// Stands in for OpenAI so tests exercise ingestion and retrieval without a network call
/// or an API key. Hashes words into the real dimension count and normalises, so texts that
/// share vocabulary genuinely land closer together — enough for relevance ordering to mean
/// something in a test.
/// </summary>
public sealed class DeterministicEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    private static readonly char[] Separators = [' ', '\n', '\r', '\t', '.', ',', ';', ':', '!', '?', '(', ')', '-', '"', '\''];

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var embeddings = values.Select(value => new Embedding<float>(Embed(value))).ToList();
        return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(embeddings));
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private static float[] Embed(string text)
    {
        var vector = new float[EmbeddingOptions.Dimensions];

        foreach (var word in text.ToLowerInvariant().Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            var slot = (int)((uint)word.GetDeterministicHash() % EmbeddingOptions.Dimensions);
            vector[slot] += 1f;
        }

        var magnitude = MathF.Sqrt(vector.Sum(v => v * v));
        if (magnitude == 0)
        {
            // pgvector's cosine distance is undefined for a zero vector; give empty text a fixed direction.
            vector[0] = 1f;
            return vector;
        }

        for (var i = 0; i < vector.Length; i++)
        {
            vector[i] /= magnitude;
        }

        return vector;
    }
}

internal static class HashExtensions
{
    /// <summary>string.GetHashCode is randomised per process; this must be stable across runs.</summary>
    public static int GetDeterministicHash(this string value)
    {
        unchecked
        {
            var hash = 23;
            foreach (var c in value)
            {
                hash = (hash * 31) + c;
            }

            return hash;
        }
    }
}
