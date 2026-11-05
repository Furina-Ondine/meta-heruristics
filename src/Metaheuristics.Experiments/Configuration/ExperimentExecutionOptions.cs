namespace Anastasya.Metaheuristics.Experiments.Configuration;

/// <summary>
/// 配置 Experiment 的必需文件输出、全局并发度和共享 seed 序列来源。
/// </summary>
/// <remarks>在传入 <c>ExperimentRunner.RunAsync</c> 前完成初始化。Runner 在启动时复制显式 seed 列表。</remarks>
public sealed class ExperimentExecutionOptions
{
    /// <summary>创建具有必需输出目标的实验执行配置。</summary>
    /// <param name="output">文件输出类型、根目录及可选内容。</param>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> 为 <see langword="null"/>。</exception>
    public ExperimentExecutionOptions(ExperimentOutputOption output)
    {
        Output = output ?? throw new ArgumentNullException(nameof(output));
    }

    /// <summary>
    /// 获取或设置同时执行的 RunGroup 上限；默认使用逻辑处理器数量。
    /// </summary>
    public int GlobalMaxConcurrency { get; init; } = Environment.ProcessorCount;

    /// <summary>
    /// 获取或设置未显式提供 seed 列表时使用的基础种子。
    /// </summary>
    public ulong BaseSeed { get; init; }

    /// <summary>
    /// 获取或设置可选的显式共享 seed 列表。
    /// </summary>
    /// <remarks>
    /// Runner 在启动时复制列表。列表必须覆盖所有 Case 中最大的 Repetition 数。
    /// 不同 Case 的相同 Repetition 默认读取同一个 seed。
    /// </remarks>
    public IReadOnlyList<ulong>? Seeds { get; init; }

    /// <summary>获取必需的文件输出配置，实际批次位于其根目录下。</summary>
    public ExperimentOutputOption Output { get; }
}
