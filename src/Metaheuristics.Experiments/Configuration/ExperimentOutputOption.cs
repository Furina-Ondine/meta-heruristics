namespace Anastasya.Metaheuristics.Experiments.Configuration;

/// <summary>指定实验结果的输出格式、目录和内容。</summary>
public sealed class ExperimentOutputOption
{
    /// <summary>创建输出选项。每次实验执行在指定根目录下新建一个批次目录。</summary>
    /// <param name="outputType">输出格式。</param>
    /// <param name="outputTarget">本地输出根目录。</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outputType"/> 未定义。</exception>
    /// <exception cref="ArgumentException"><paramref name="outputTarget"/> 为 <see langword="null"/>、空字符串或只包含空白。</exception>
    public ExperimentOutputOption(ExperimentOutputType outputType, string outputTarget)
    {
        if (!Enum.IsDefined(outputType))
        {
            throw new ArgumentOutOfRangeException(nameof(outputType));
        }

        if (string.IsNullOrWhiteSpace(outputTarget))
        {
            throw new ArgumentException("An output target cannot be empty or whitespace.", nameof(outputTarget));
        }

        OutputType = outputType;
        OutputTarget = outputTarget;
    }

    /// <summary>获取输出格式。</summary>
    public ExperimentOutputType OutputType { get; }

    /// <summary>获取本地输出根目录。</summary>
    public string OutputTarget { get; }

    /// <summary>获取或设置同时用作批次目录名和 <c>batch_id</c> 的标识。</summary>
    /// <remarks>显式值必须是一个目录名分量。同名文件或目录会使批次准备失败。省略时由 Runner 生成未占用的名称。</remarks>
    public string? BatchId { get; init; }

    /// <summary>获取或设置是否将成功 run 的最终位置保存为 JSON 数组列，默认启用。</summary>
    /// <remarks>关闭后省略整列。开启时，缺失位置留空，非有限分量使用 JSON 字符串表示。</remarks>
    public bool SavePosition { get; init; } = true;

    /// <summary>获取或设置是否保存成功 run 已采集的轨迹，默认启用。</summary>
    /// <remarks>轨迹采集由运行选项决定。每个成功且有采集点的 run 各写一个轨迹文件。</remarks>
    public bool SaveTrace { get; init; } = true;

    /// <summary>获取或设置批次汇总的统计列，默认输出目标值及耗时统计。</summary>
    /// <remarks>批次准备时拒绝 <see cref="ExperimentSummaryMetrics.All"/> 之外的位。</remarks>
    public ExperimentSummaryMetrics SummaryMetrics { get; init; } = ExperimentSummaryMetrics.Default;
}
