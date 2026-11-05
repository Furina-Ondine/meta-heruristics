namespace Anastasya.Metaheuristics.Experiments.Configuration;

/// <summary>指定实验结果的输出格式、目标和可选内容。</summary>
public sealed class ExperimentOutputOption
{
    /// <summary>创建输出选项；CSV 目标是本地输出根目录，每次执行新建一个批次目录。</summary>
    /// <param name="outputType">输出格式。</param>
    /// <param name="outputTarget">非空白的输出目标。</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outputType"/> 未定义。</exception>
    /// <exception cref="ArgumentException"><paramref name="outputTarget"/> 为空白。</exception>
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

    /// <summary>获取配置的输出根目录；每次执行在其中新建可区分的批次目录。</summary>
    public string OutputTarget { get; }

    /// <summary>获取或设置是否将成功 run 的位置保存为 JSON 数组列，默认为 true；关闭时省略该列。</summary>
    /// <remarks>缺失位置留空；NaN、Infinity 和 -Infinity 分量编码为同名 JSON 字符串，其余分量为数值。</remarks>
    public bool SavePosition { get; init; } = true;

    /// <summary>获取或设置是否保存已采集的非空轨迹，默认为 true；不改变轨迹采集配置。</summary>
    /// <remarks>仅保存成功 run 已采集的非空轨迹，并在对应明细中记录相对文件路径。</remarks>
    public bool SaveTrace { get; init; } = true;
}
