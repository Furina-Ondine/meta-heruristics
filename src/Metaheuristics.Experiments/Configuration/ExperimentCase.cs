using System.Collections.Frozen;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;

namespace Anastasya.Metaheuristics.Experiments.Configuration;

/// <summary>
/// 表示可由 Experiment 规划为一个或多个 RunGroup 的实验案例。
/// </summary>
public abstract class ExperimentCase
{
    /// <summary>
    /// 初始化实验案例的稳定标识、重复次数和并发上限。
    /// </summary>
    /// <param name="id">在所属 Experiment 内唯一的非空标识。</param>
    /// <param name="repetitions">独立运行次数，必须为正数。</param>
    /// <param name="caseMaxConcurrency">Case 的并发上限，必须位于<c>1</c>到<paramref name="repetitions"/>之间。</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> 为空或只包含空白。</exception>
    /// <exception cref="ArgumentOutOfRangeException">重复次数不是正数，或并发上限超出允许范围。</exception>
    protected ExperimentCase(string id, int repetitions, int caseMaxConcurrency)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("A case identifier cannot be empty or whitespace.", nameof(id));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(repetitions);
        if (caseMaxConcurrency <= 0 || caseMaxConcurrency > repetitions)
        {
            throw new ArgumentOutOfRangeException(
                nameof(caseMaxConcurrency),
                "The case concurrency limit must be between one and the repetition count.");
        }

        Id = id;
        Repetitions = repetitions;
        CaseMaxConcurrency = caseMaxConcurrency;
    }

    /// <summary>
    /// 获取在所属 Experiment 内唯一的案例标识。
    /// </summary>
    public string Id { get; }

    /// <summary>
    /// 获取案例包含的独立运行次数。
    /// </summary>
    public int Repetitions { get; }

    /// <summary>
    /// 获取该 Case 的并发上限。Runner 按此数量均衡拆分 RunGroup。
    /// </summary>
    public int CaseMaxConcurrency { get; }

    internal abstract IReadOnlyDictionary<string, object?> Conditions { get; }

    internal abstract ExperimentGroupSetup CreateGroup(ExperimentGroupContext context);
}

/// <summary>
/// 表示携带强类型配置和 Group 工厂的实验案例。
/// </summary>
/// <remarks>若多个 Group 并发调用工厂，应确保共享的配置和底层数据保持不可变。</remarks>
/// <typeparam name="TConfiguration">用户定义的不可变案例配置类型。</typeparam>
public sealed class ExperimentCase<TConfiguration> : ExperimentCase
{
    private readonly ExperimentGroupFactory<TConfiguration> _createGroup;

    /// <summary>
    /// 创建强类型实验案例。
    /// </summary>
    /// <param name="id">在所属 Experiment 内唯一的案例标识。</param>
    /// <param name="configuration">按通常的赋值语义保存，并传给每次 Group 工厂调用的配置。</param>
    /// <param name="repetitions">独立运行次数，必须为正数。</param>
    /// <param name="createGroup">遵循 <see cref="ExperimentGroupFactory{TConfiguration}"/> 契约的 Group 工厂。</param>
    /// <param name="caseMaxConcurrency">Case 的并发上限，取值从一到 <paramref name="repetitions"/>（含边界）。默认为一，表示 Case 内顺序运行。</param>
    /// <param name="conditions">追加到两张主表的可选条件。构造时浅复制键值关联，批次准备时使用值的默认 <c>ToString()</c>，空值输出为空字段。</param>
    /// <remarks>条件名按区分大小写的序号比较。与任何内置列同名会在批次准备时报告错误，包括本次省略的可选列。</remarks>
    /// <exception cref="ArgumentNullException">配置或工厂为 <see langword="null"/>。</exception>
    /// <exception cref="ArgumentException"><paramref name="id"/> 为空或只包含空白。</exception>
    /// <exception cref="ArgumentOutOfRangeException">重复次数不是正数，或并发上限超出允许范围。</exception>
    public ExperimentCase(
        string id,
        TConfiguration configuration,
        int repetitions,
        ExperimentGroupFactory<TConfiguration> createGroup,
        int caseMaxConcurrency = 1,
        IReadOnlyDictionary<string, object?>? conditions = null)
        : base(id, repetitions, caseMaxConcurrency)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        Configuration = configuration;
        _createGroup = createGroup ?? throw new ArgumentNullException(nameof(createGroup));
        Conditions = conditions?.ToFrozenDictionary(StringComparer.Ordinal) ?? FrozenDictionary<string, object?>.Empty;
    }

    /// <summary>
    /// 获取传给 Group 工厂的强类型配置。
    /// </summary>
    public TConfiguration Configuration { get; }

    internal override IReadOnlyDictionary<string, object?> Conditions { get; }

    internal override ExperimentGroupSetup CreateGroup(ExperimentGroupContext context)
    {
        return _createGroup(Configuration, context)
            ?? throw new InvalidOperationException("The experiment group factory returned null.");
    }
}

/// <summary>
/// 为一个 RunGroup 创建独立 Problem、Optimizer 和运行选项。
/// </summary>
/// <remarks>
/// 每个 RunGroup 首次执行时调用一次。某个 run 以非取消异常失败后，还会为该 Group 的剩余 repetition 再次调用。
/// 不同 Group 的工厂可能并发调用。
/// 每次调用都必须返回一组新的 Group 独占组件，尤其不能返回发生异常的 Optimizer，也不能让不同 Group 共享可变组件。
/// 非取消的工厂异常会将受影响的 repetition 记录为 <c>Failed</c>。首次创建失败影响整个 Group，重建失败影响剩余部分。
/// 调用方已请求取消时，工厂抛出的 <see cref="OperationCanceledException"/> 会结束该 Group，剩余 repetition 记为 <c>NotStarted</c>。
/// </remarks>
/// <typeparam name="TConfiguration">强类型案例配置。</typeparam>
/// <param name="configuration">案例配置。</param>
/// <param name="context">当前 Group 的稳定编号、Repetition 和 seed。</param>
/// <returns>当前 Group 独占的执行组件。</returns>
public delegate ExperimentGroupSetup ExperimentGroupFactory<TConfiguration>(
    TConfiguration configuration,
    ExperimentGroupContext context);

/// <summary>
/// 提供 Group 工厂创建隔离组件时所需的规划信息。
/// </summary>
/// <remarks>首次创建和失败后重建接收同一个上下文，区间和 seed 始终覆盖该 Group 的完整计划。</remarks>
public sealed class ExperimentGroupContext
{
    private readonly ulong[] _seeds;

    internal ExperimentGroupContext(
        int caseIndex,
        string caseId,
        int groupIndex,
        int firstRepetition,
        int repetitionCount,
        ulong[] seeds,
        CancellationToken cancellationToken)
    {
        CaseIndex = caseIndex;
        CaseId = caseId;
        GroupIndex = groupIndex;
        FirstRepetition = firstRepetition;
        RepetitionCount = repetitionCount;
        _seeds = seeds;
        CancellationToken = cancellationToken;
    }

    internal int CaseIndex { get; }

    /// <summary>
    /// 获取所属 Case 的稳定标识。
    /// </summary>
    public string CaseId { get; }

    /// <summary>
    /// 获取当前 Group 在 Case 内从零开始的编号。
    /// </summary>
    public int GroupIndex { get; }

    /// <summary>
    /// 获取当前 Group 的第一个 repetition 下标（从零开始）。
    /// </summary>
    public int FirstRepetition { get; }

    /// <summary>
    /// 获取当前 Group 顺序执行的连续 repetition 数量。
    /// </summary>
    public int RepetitionCount { get; }

    /// <summary>
    /// 获取当前 Group 的只读 seed 切片，位置 <c>i</c> 对应 <c>FirstRepetition + i</c>。
    /// </summary>
    public ReadOnlySpan<ulong> Seeds => _seeds.AsSpan(FirstRepetition, RepetitionCount);

    /// <summary>
    /// 获取调用方传给 ExperimentRunner 的原始取消令牌。
    /// </summary>
    /// <remarks>工厂可通过它观察调用方取消。批次保存故障触发的内部调度停止由 Runner 处理。</remarks>
    public CancellationToken CancellationToken { get; }
}

/// <summary>
/// 保存一个 RunGroup 独占的 Problem、Optimizer 和可复用运行选项。
/// </summary>
/// <remarks>组件只能在所属 Group 内顺序使用。发生运行异常时丢弃 Optimizer。组件附带的外部资源由调用方管理。</remarks>
public sealed class ExperimentGroupSetup
{
    /// <summary>
    /// 创建 RunGroup 执行组件集合。
    /// </summary>
    /// <param name="problem">当前 Group 独占的问题实例。</param>
    /// <param name="optimizer">当前 Group 独占的有状态优化器实例。</param>
    /// <param name="runOptions">Group 内各 run 复用的停止和轨迹配置。</param>
    /// <exception cref="ArgumentNullException">任一组件为 <see langword="null"/>。</exception>
    public ExperimentGroupSetup(ContinuousProblem problem, IOptimizer optimizer, OptimizationRunOptions runOptions)
    {
        Problem = problem ?? throw new ArgumentNullException(nameof(problem));
        Optimizer = optimizer ?? throw new ArgumentNullException(nameof(optimizer));
        RunOptions = runOptions ?? throw new ArgumentNullException(nameof(runOptions));
    }

    /// <summary>
    /// 获取当前 Group 独占的问题实例。
    /// </summary>
    public ContinuousProblem Problem { get; }

    /// <summary>
    /// 获取当前 Group 独占并在顺序 run 之间复用的优化器。
    /// </summary>
    public IOptimizer Optimizer { get; }

    /// <summary>
    /// 获取 Group 内各 run 复用的停止和轨迹配置。
    /// </summary>
    public OptimizationRunOptions RunOptions { get; }
}
