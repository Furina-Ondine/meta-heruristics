namespace Anastasya.Metaheuristics.Experiments.Configuration;

/// <summary>
/// 配置 Experiment 的必需输出、全局并发度和共享 seed 序列来源。
/// </summary>
public sealed class ExperimentExecutionOptions
{
    /// <summary>使用指定的输出设置创建执行选项。</summary>
    /// <param name="output">当前批次使用的文件输出设置。</param>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> 为 <see langword="null"/>。</exception>
    public ExperimentExecutionOptions(ExperimentOutputOption output)
    {
        Output = output ?? throw new ArgumentNullException(nameof(output));
    }

    /// <summary>获取文件输出设置。</summary>
    public ExperimentOutputOption Output { get; }

    /// <summary>
    /// 获取或设置同时执行的 RunGroup 上限；默认使用逻辑处理器数量。
    /// </summary>
    /// <remarks>必须为正数。活跃的 Group 在等待文件写入时仍占用一个并发名额。</remarks>
    public int GlobalMaxConcurrency { get; init; } = Environment.ProcessorCount;

    /// <summary>
    /// 获取或设置未显式提供 seed 列表时使用的基础种子。
    /// </summary>
    /// <remarks>按基础种子加从零开始的 repetition 下标派生，以 <see cref="ulong"/> 回绕。</remarks>
    public ulong BaseSeed { get; init; }

    /// <summary>
    /// 获取或设置可选的显式共享 seed 列表。
    /// </summary>
    /// <remarks>
    /// 列表必须覆盖所有 Case 中最大的重复次数。准备批次时仅复制所需前缀，调用方须保证该过程中的列表内容稳定。
    /// 不同 Case 的相同 repetition 使用同一个 seed，与拆组及调度顺序无关。
    /// </remarks>
    public IReadOnlyList<ulong>? Seeds { get; init; }
}
