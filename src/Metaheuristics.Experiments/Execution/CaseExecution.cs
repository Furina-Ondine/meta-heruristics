using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Output;
using Anastasya.Metaheuristics.Experiments.Results;

namespace Anastasya.Metaheuristics.Experiments.Execution;

// 每个 Case 的唯一输出和统计临界区；Group 只保留顺序提交进度。
internal sealed class CaseExecution
{
    private readonly object _gate = new();
    private readonly RunGroupPlan[] _groups;
    private readonly int[] _nextOffsets;
    private readonly CsvCaseOutput _output;
    private List<RunMetrics>? _samples = [];
    private List<double>? _objectives = [];
    private int _remainingGroups;
    private int _startedGroups;
    private int _dimension;
    private int _succeeded;
    private int _failed;
    private int _canceled;
    private int _notStarted;
    private int _feasible;
    private bool _completed;

    internal CaseExecution(ExperimentCase item, RunGroupPlan[] groups, CsvCaseOutput output)
    {
        _groups = groups;
        _nextOffsets = new int[item.RunGroupCount];
        _remainingGroups = item.RunGroupCount;
        _output = output;
    }

    internal void GroupStarted() => Interlocked.Increment(ref _startedGroups);

    internal void GroupCompleted()
    {
        if (Interlocked.Decrement(ref _remainingGroups) == 0)
        {
            Complete();
        }
    }

    internal void EnsureDimension(int dimension)
    {
        var existing = Interlocked.CompareExchange(ref _dimension, dimension, 0);
        if (existing != 0 && existing != dimension)
        {
            throw new InvalidOperationException("All run groups in an experiment case must use the same problem dimension.");
        }
    }

    internal void EnsurePositionLength(int length)
    {
        if (length != Volatile.Read(ref _dimension))
        {
            throw new ArgumentException("The position length must match the problem dimension.", nameof(length));
        }
    }

    internal void Record(RunGroupPlan group, int offset, ExperimentExecutionStatus status, OptimizationRunSummary? summary, ReadOnlySpan<double> position, Exception? exception)
    {
        lock (_gate)
        {
            _output.WriteRun(group.GroupIndex, group.RepetitionIndices[offset], group.Seeds[offset], status, summary, position, exception);
            switch (status)
            {
                case ExperimentExecutionStatus.Succeeded:
                    _succeeded++;
                    _samples!.Add(new RunMetrics(summary!.Iterations, summary.Evaluations, summary.Duration.Ticks));
                    if (summary.BestEvaluation.Constraints.IsFeasible)
                    {
                        _feasible++;
                        _objectives!.Add(summary.BestEvaluation.Objective);
                    }

                    break;
                case ExperimentExecutionStatus.Failed:
                    _failed++;
                    break;
                case ExperimentExecutionStatus.Canceled:
                    _canceled++;
                    break;
                case ExperimentExecutionStatus.NotStarted:
                    _notStarted++;
                    break;
            }

            _nextOffsets[group.GroupIndex] = offset + 1;
        }
    }

    internal void Complete()
    {
        lock (_gate)
        {
            if (_completed)
            {
                return;
            }

            foreach (var group in _groups)
            {
                for (var offset = _nextOffsets[group.GroupIndex]; offset < group.RepetitionIndices.Length; offset++)
                {
                    Record(group, offset, ExperimentExecutionStatus.NotStarted, null, default, null);
                }
            }

            var counts = new ExperimentRunCounts(_succeeded, _failed, _canceled, _notStarted);
            var statistics = ExperimentStatisticsCalculator.Create(counts, _feasible, _samples!, _objectives!);
            _output.Complete(ResolveStatus(counts), statistics);
            ReleaseSamples();
            _completed = true;
        }
    }

    internal void ReleaseSamples()
    {
        _samples = null;
        _objectives = null;
    }

    private ExperimentExecutionStatus ResolveStatus(ExperimentRunCounts counts)
    {
        if (Volatile.Read(ref _startedGroups) == 0)
        {
            return ExperimentExecutionStatus.NotStarted;
        }

        if (counts.Canceled > 0 || counts.NotStarted > 0)
        {
            return ExperimentExecutionStatus.Canceled;
        }

        return counts.Failed > 0 ? ExperimentExecutionStatus.Failed : ExperimentExecutionStatus.Succeeded;
    }
}
