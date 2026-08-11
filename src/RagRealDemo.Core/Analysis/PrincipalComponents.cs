namespace RagRealDemo.Core.Analysis;

/// <summary>
/// A basis for flattening embeddings onto a page: the corpus mean, and the two directions
/// along which this corpus varies most.
/// </summary>
/// <remarks>
/// A projection from 1536 dimensions to 2 discards almost everything. Two points that land
/// on top of each other here are not necessarily neighbours in the real space, and the
/// picture must never be presented as the reason something was or was not retrieved —
/// cosine distance is that reason. This exists because a scatter plot builds intuition that
/// a column of numbers cannot, not because it is true.
/// </remarks>
public sealed record ProjectionBasis(float[] Mean, float[] First, float[] Second, double FirstShare, double SecondShare)
{
    public (double X, double Y) Project(IReadOnlyList<float> vector)
    {
        double x = 0;
        double y = 0;

        for (var i = 0; i < Mean.Length; i++)
        {
            var centred = vector[i] - Mean[i];
            x += centred * First[i];
            y += centred * Second[i];
        }

        return (x, y);
    }
}

/// <summary>
/// Finds the two strongest directions of variation by power iteration. Deliberately
/// dependency-free: this is about sixty lines, and a matrix library would be the largest
/// thing in the project.
/// </summary>
public static class PrincipalComponents
{
    private const int Iterations = 64;

    public static ProjectionBasis? Compute(IReadOnlyList<float[]> vectors)
    {
        if (vectors.Count < 2)
        {
            return null;
        }

        var dimensions = vectors[0].Length;
        var mean = new float[dimensions];

        foreach (var vector in vectors)
        {
            for (var i = 0; i < dimensions; i++)
            {
                mean[i] += vector[i];
            }
        }

        for (var i = 0; i < dimensions; i++)
        {
            mean[i] /= vectors.Count;
        }

        var centred = vectors
            .Select(v =>
            {
                var row = new float[dimensions];
                for (var i = 0; i < dimensions; i++)
                {
                    row[i] = v[i] - mean[i];
                }

                return row;
            })
            .ToList();

        var totalVariance = centred.Sum(row => row.Sum(value => (double)value * value));
        if (totalVariance <= double.Epsilon)
        {
            return null;
        }

        var first = DominantDirection(centred, dimensions, []);
        var second = DominantDirection(centred, dimensions, [first]);

        return new ProjectionBasis(
            mean,
            first,
            second,
            Variance(centred, first) / totalVariance,
            Variance(centred, second) / totalVariance);
    }

    /// <summary>
    /// Repeatedly applies the covariance to a vector; it converges on the direction of
    /// greatest variance. Previously found directions are subtracted out each round so the
    /// second component comes back orthogonal to the first.
    /// </summary>
    private static float[] DominantDirection(List<float[]> rows, int dimensions, float[][] exclude)
    {
        var direction = new float[dimensions];
        for (var i = 0; i < dimensions; i++)
        {
            // A fixed, spread-out start rather than random: the same corpus must produce the
            // same picture every time, or a learner will think the data moved.
            direction[i] = MathF.Sin(i * 0.37f) + 0.001f;
        }

        Orthogonalise(direction, exclude);
        Normalise(direction);

        var next = new float[dimensions];

        for (var iteration = 0; iteration < Iterations; iteration++)
        {
            Array.Clear(next);

            foreach (var row in rows)
            {
                double projection = 0;
                for (var i = 0; i < dimensions; i++)
                {
                    projection += row[i] * direction[i];
                }

                for (var i = 0; i < dimensions; i++)
                {
                    next[i] += (float)(projection * row[i]);
                }
            }

            Orthogonalise(next, exclude);
            if (!Normalise(next))
            {
                break;
            }

            (direction, next) = (next, direction);
        }

        return direction;
    }

    private static void Orthogonalise(float[] vector, float[][] against)
    {
        foreach (var basis in against)
        {
            double dot = 0;
            for (var i = 0; i < vector.Length; i++)
            {
                dot += vector[i] * basis[i];
            }

            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] -= (float)(dot * basis[i]);
            }
        }
    }

    private static bool Normalise(float[] vector)
    {
        double sum = 0;
        foreach (var value in vector)
        {
            sum += (double)value * value;
        }

        var magnitude = Math.Sqrt(sum);
        if (magnitude <= 1e-9)
        {
            return false;
        }

        for (var i = 0; i < vector.Length; i++)
        {
            vector[i] = (float)(vector[i] / magnitude);
        }

        return true;
    }

    private static double Variance(List<float[]> rows, float[] direction)
    {
        double total = 0;

        foreach (var row in rows)
        {
            double projection = 0;
            for (var i = 0; i < row.Length; i++)
            {
                projection += row[i] * direction[i];
            }

            total += projection * projection;
        }

        return total;
    }
}
