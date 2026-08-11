using RagRealDemo.Core.Analysis;
using Shouldly;

namespace RagRealDemo.Tests;

public class PrincipalComponentsTests
{
    /// <summary>Points spread along one axis and barely along a second, in 8 dimensions.</summary>
    private static List<float[]> Spread()
    {
        var vectors = new List<float[]>();

        for (var i = -10; i <= 10; i++)
        {
            var vector = new float[8];
            vector[3] = i;               // the dominant direction
            vector[5] = i % 3 * 0.1f;    // a much weaker one
            vectors.Add(vector);
        }

        return vectors;
    }

    [Fact]
    public void The_first_component_follows_the_direction_of_greatest_spread()
    {
        var basis = PrincipalComponents.Compute(Spread());

        basis.ShouldNotBeNull();

        // Sign is arbitrary in an eigenvector; the axis it lies along is not.
        Math.Abs(basis.First[3]).ShouldBeGreaterThan(0.9f);
        basis.FirstShare.ShouldBeGreaterThan(0.9);
    }

    [Fact]
    public void The_two_components_are_independent_directions()
    {
        var basis = PrincipalComponents.Compute(Spread());

        basis.ShouldNotBeNull();

        var dot = basis.First.Zip(basis.Second, (a, b) => (double)a * b).Sum();
        Math.Abs(dot).ShouldBeLessThan(1e-3, "the second component must not repeat the first");
    }

    [Fact]
    public void The_same_corpus_always_projects_to_the_same_picture()
    {
        // A learner who reloads the page and sees the points move will conclude the data
        // changed. The starting vector is fixed rather than random for exactly this reason.
        var first = PrincipalComponents.Compute(Spread())!;
        var second = PrincipalComponents.Compute(Spread())!;

        var point = Spread()[4];
        first.Project(point).ShouldBe(second.Project(point));
    }

    [Fact]
    public void A_corpus_with_nothing_to_compare_has_no_projection()
    {
        PrincipalComponents.Compute([new float[8]]).ShouldBeNull();
        PrincipalComponents.Compute([new float[8], new float[8]]).ShouldBeNull();
    }
}
