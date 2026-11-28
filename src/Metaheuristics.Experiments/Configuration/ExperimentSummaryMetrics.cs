namespace Anastasya.Metaheuristics.Experiments.Configuration;

/// <summary>选择实验 Case 汇总中的统计列。</summary>
/// <remarks>
/// 可按位组合单列和整组选项。目标值使用成功且可行的样本，迭代数、评价次数和耗时使用全部成功样本。
/// 空样本的所选计数列输出零。未定义的统计量留空，包括实际样本数为一时的标准差。
/// </remarks>
[Flags]
public enum ExperimentSummaryMetrics : ulong
{
    /// <summary>只输出固定列及条件列。</summary>
    None = 0,

    /// <summary>成功且可行的目标值样本数。</summary>
    ObjectiveSampleCount = 1UL << 0,
    /// <summary>目标值最小值。</summary>
    ObjectiveMinimum = 1UL << 1,
    /// <summary>目标值最大值。</summary>
    ObjectiveMaximum = 1UL << 2,
    /// <summary>目标值均值。</summary>
    ObjectiveMean = 1UL << 3,
    /// <summary>目标值中位数。</summary>
    ObjectiveMedian = 1UL << 4,
    /// <summary>目标值样本标准差。</summary>
    ObjectiveStandardDeviation = 1UL << 5,

    /// <summary>迭代数样本数。</summary>
    IterationsSampleCount = 1UL << 6,
    /// <summary>迭代数最小值。</summary>
    IterationsMinimum = 1UL << 7,
    /// <summary>迭代数最大值。</summary>
    IterationsMaximum = 1UL << 8,
    /// <summary>迭代数均值。</summary>
    IterationsMean = 1UL << 9,
    /// <summary>迭代数中位数。</summary>
    IterationsMedian = 1UL << 10,
    /// <summary>迭代数样本标准差。</summary>
    IterationsStandardDeviation = 1UL << 11,

    /// <summary>评价次数样本数。</summary>
    EvaluationsSampleCount = 1UL << 12,
    /// <summary>评价次数最小值。</summary>
    EvaluationsMinimum = 1UL << 13,
    /// <summary>评价次数最大值。</summary>
    EvaluationsMaximum = 1UL << 14,
    /// <summary>评价次数均值。</summary>
    EvaluationsMean = 1UL << 15,
    /// <summary>评价次数中位数。</summary>
    EvaluationsMedian = 1UL << 16,
    /// <summary>评价次数样本标准差。</summary>
    EvaluationsStandardDeviation = 1UL << 17,

    /// <summary>耗时样本数。</summary>
    DurationSampleCount = 1UL << 18,
    /// <summary>耗时最小值。</summary>
    DurationMinimum = 1UL << 19,
    /// <summary>耗时最大值。</summary>
    DurationMaximum = 1UL << 20,
    /// <summary>耗时均值。</summary>
    DurationMean = 1UL << 21,
    /// <summary>耗时中位数。</summary>
    DurationMedian = 1UL << 22,
    /// <summary>耗时样本标准差。</summary>
    DurationStandardDeviation = 1UL << 23,

    /// <summary>全部目标值统计列。</summary>
    Objective = ObjectiveSampleCount | ObjectiveMinimum | ObjectiveMaximum
        | ObjectiveMean | ObjectiveMedian | ObjectiveStandardDeviation,
    /// <summary>全部迭代数统计列。</summary>
    Iterations = IterationsSampleCount | IterationsMinimum | IterationsMaximum
        | IterationsMean | IterationsMedian | IterationsStandardDeviation,
    /// <summary>全部评价次数统计列。</summary>
    Evaluations = EvaluationsSampleCount | EvaluationsMinimum | EvaluationsMaximum
        | EvaluationsMean | EvaluationsMedian | EvaluationsStandardDeviation,
    /// <summary>全部耗时统计列。</summary>
    Duration = DurationSampleCount | DurationMinimum | DurationMaximum
        | DurationMean | DurationMedian | DurationStandardDeviation,

    /// <summary>默认选择目标值和耗时统计列。</summary>
    Default = Objective | Duration,
    /// <summary>全部可选统计列。</summary>
    All = Objective | Iterations | Evaluations | Duration,
}
