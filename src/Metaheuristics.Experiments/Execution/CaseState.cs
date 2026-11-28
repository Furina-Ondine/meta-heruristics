using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Results;

namespace Anastasya.Metaheuristics.Experiments.Execution;

internal sealed class CaseState
{
    private readonly Lock _gate = new();
    private readonly MetricSelection _objectiveMetrics;
    private readonly MetricSelection _iterationsMetrics;
    private readonly MetricSelection _evaluationsMetrics;
    private readonly MetricSelection _durationMetrics;
    private List<double>? _objectives;
    private List<double>? _iterations;
    private List<double>? _evaluations;
    private List<double>? _durationTicks;
    private int? _dimension;
    private bool _started;
    private int _concurrentRuns;

    public CaseState(int plannedRuns, ExperimentSummaryMetrics metrics)
    {
        PlannedRuns = plannedRuns;
        _objectiveMetrics = metrics.ForMetricGroup(ExperimentSummaryMetrics.ObjectiveSampleCount);
        _iterationsMetrics = metrics.ForMetricGroup(ExperimentSummaryMetrics.IterationsSampleCount);
        _evaluationsMetrics = metrics.ForMetricGroup(ExperimentSummaryMetrics.EvaluationsSampleCount);
        _durationMetrics = metrics.ForMetricGroup(ExperimentSummaryMetrics.DurationSampleCount);
    }

    public int PlannedRuns { get; }

    // 以下汇总属性由取得汇总权的调用者读取，此时各 Group 已结束对本 Case 的写入。
    public int PeakConcurrentRuns { get; private set; }

    public int SucceededCount { get; private set; }

    public int FailedCount { get; private set; }

    public int CanceledCount { get; private set; }

    public int NotStartedCount { get; private set; }

    public int FeasibleCount { get; private set; }

    public int InfeasibleCount => SucceededCount - FeasibleCount;

    public double? FeasibleRate => SucceededCount == 0 ? null : (double)FeasibleCount / SucceededCount;

    public ExperimentStatus Status
    {
        get
        {
            if (!_started)
            {
                return ExperimentStatus.NotStarted;
            }

            if (CanceledCount != 0 || NotStartedCount != 0)
            {
                return ExperimentStatus.Canceled;
            }

            return FailedCount != 0 ? ExperimentStatus.Failed : ExperimentStatus.Succeeded;
        }
    }

    public void MarkStarted()
    {
        lock (_gate)
        {
            _started = true;
        }
    }

    public void ValidateDimension(int dimension)
    {
        lock (_gate)
        {
            _dimension ??= dimension;
            if (_dimension != dimension)
            {
                throw new InvalidOperationException(
                    "All run groups in an experiment case must use the same problem dimension.");
            }
        }
    }

    public void EnterRun()
    {
        lock (_gate)
        {
            _concurrentRuns++;
            PeakConcurrentRuns = Math.Max(PeakConcurrentRuns, _concurrentRuns);
        }
    }

    public void ExitRun()
    {
        lock (_gate)
        {
            _concurrentRuns--;
        }
    }

    // 每条明细提交后只记录一次。返回 true 的调用者独占样本，可在锁外排序、写汇总并释放样本。
    public bool Record(ExperimentStatus status, OptimizationRunSummary? summary = null)
    {
        lock (_gate)
        {
            switch (status)
            {
                case ExperimentStatus.Succeeded:
                    RecordSuccess(summary!);
                    break;
                case ExperimentStatus.Failed:
                    FailedCount++;
                    break;
                case ExperimentStatus.Canceled:
                    CanceledCount++;
                    break;
                case ExperimentStatus.NotStarted:
                    NotStartedCount++;
                    break;
            }

            return SucceededCount + FailedCount + CanceledCount + NotStartedCount == PlannedRuns;
        }
    }

    public CaseStatistics CalculateStatistics() => new(
        ExperimentStatisticsCalculator.CreateNumeric(_objectives, _objectiveMetrics),
        ExperimentStatisticsCalculator.CreateNumeric(_iterations, _iterationsMetrics),
        ExperimentStatisticsCalculator.CreateNumeric(_evaluations, _evaluationsMetrics),
        ExperimentStatisticsCalculator.CreateDuration(_durationTicks, _durationMetrics));

    public void ReleaseSamples()
    {
        _objectives = null;
        _iterations = null;
        _evaluations = null;
        _durationTicks = null;
    }

    private void RecordSuccess(OptimizationRunSummary summary)
    {
        SucceededCount++;
        var evaluation = summary.BestEvaluation;
        if (evaluation.Constraints.IsFeasible)
        {
            FeasibleCount++;
            Collect(ref _objectives, evaluation.Objective, _objectiveMetrics);
        }

        Collect(ref _iterations, summary.Iterations, _iterationsMetrics);
        Collect(ref _evaluations, summary.Evaluations, _evaluationsMetrics);
        Collect(ref _durationTicks, summary.Duration.Ticks, _durationMetrics);
    }

    private static void Collect(ref List<double>? samples, double value, MetricSelection selection)
    {
        // 只选样本数时复用状态计数，到首个实际数值样本时才分配列表。
        if ((selection & MetricSelection.Numeric) != 0)
        {
            (samples ??= []).Add(value);
        }
    }
}
