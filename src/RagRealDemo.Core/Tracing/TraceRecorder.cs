using System.Diagnostics;

namespace RagRealDemo.Core.Tracing;

/// <summary>
/// Collects the stages of one run and times each one. Timing is per stage rather than
/// cumulative, because the interesting question a learner asks is "which part is slow?".
/// </summary>
public sealed class TraceRecorder(Action<TraceStage>? onStage = null)
{
    private readonly List<TraceStage> _stages = [];
    private readonly Stopwatch _sinceLastStage = Stopwatch.StartNew();

    public IReadOnlyList<TraceStage> Stages => _stages;

    /// <summary>
    /// Records a stage, handing the builder the time elapsed since the previous one.
    /// The elapsed value is passed in rather than read inside the initialiser so the
    /// measurement cannot accidentally depend on evaluation order.
    /// </summary>
    public TStage Add<TStage>(Func<double, TStage> build)
        where TStage : TraceStage
    {
        var elapsed = _sinceLastStage.Elapsed.TotalMilliseconds;
        _sinceLastStage.Restart();

        var stage = build(elapsed);
        _stages.Add(stage);
        onStage?.Invoke(stage);

        return stage;
    }
}
