using Anastasya.Metaheuristics.Algorithms.Bat;
using Anastasya.Metaheuristics.Algorithms.Pso;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Core.Randomness;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Execution;
using Anastasya.Metaheuristics.ExperimentTutorial;

#region output-options
var mergeDemo = args.Length > 0 && args[0] == "--merge-demo";
var outputRoot = Path.GetFullPath(args.Length > (mergeDemo ? 1 : 0)
    ? args[mergeDemo ? 1 : 0]
    : Path.Combine(".artifacts", "experiment-tutorial"));
var outputOptions = new ExperimentOutputOption(ExperimentOutputType.Csv, outputRoot)
{
    SavePosition = true,
    SaveTrace = false,
};
Console.WriteLine($"Output root: {outputRoot}");
#endregion

if (mergeDemo)
{
    await RunMergeDemo(outputOptions);
    return;
}

#region execution-options
// 四组示例共享同一组 seed，便于比较相同 repetition 的结果。
const int repetitions = 3;
var seeds = new ulong[] { 10001, 10002, 10003 };
var executionOptions = new ExperimentExecutionOptions(outputOptions)
{
    Seeds = seeds,
    GlobalMaxConcurrency = 2,
};
#endregion

// 每个区域都是同一个可运行教程的一部分；后面的 factory 被这些调用复用。

#region single-case
// 先运行一个最小 Case。省略 runGroupCount 时，每个 Case 使用一个顺序 RunGroup。
#region single-configuration
var singleCaseId = "single-sphere-pso";
var singleCaseConfiguration = new CaseConfiguration(
    AlgorithmKind.Pso,
    ProblemKind.Sphere,
    Dimension: 2,
    PopulationSize: 20,
    MaxIterations: 10,
    LowerBound: -5,
    UpperBound: 5);
#endregion
#region case-definition
var singleCase = new ExperimentCase<CaseConfiguration>(
    id: singleCaseId,
    configuration: singleCaseConfiguration,
    repetitions: repetitions,
    createGroup: static (configuration, _) => CreateGroup(configuration),
    conditions: CreateConditions(singleCaseConfiguration));
#endregion
#region execute-experiment
await ExperimentRunner.RunAsync(
    new ExperimentDefinition(
    [
        singleCase,
    ]),
    executionOptions);
#endregion
#endregion

#region parameter-grid
// 参数网格由调用方展开；每个参数组合都有独立的 CaseId 和 Configuration。
#region grid-expansion
var gridCases = new List<ExperimentCase>();
// 这里固定 Sphere 和维度，只扫描种群规模与迭代上限。
const int gridDimension = 2;
foreach (var populationSize in new[] { 20, 40 })
{
    foreach (var maxIterations in new[] { 10, 20 })
    {
        var configuration = new CaseConfiguration(
            AlgorithmKind.Pso,
            ProblemKind.Sphere,
            gridDimension,
            populationSize,
            maxIterations,
            LowerBound: -5,
            UpperBound: 5);
        var caseId = $"grid-pso-sphere-pop{populationSize}-iter{maxIterations}";
        gridCases.Add(CreateCase(caseId, configuration, repetitions));
    }
}
#endregion

await ExperimentRunner.RunAsync(
    new ExperimentDefinition(gridCases),
    executionOptions);
#endregion

#region algorithm-comparison
// 固定同一个 Sphere 场景、迭代上限和种群规模，只改变算法；相同 repetition 使用相同 seed。
var algorithmCases = new List<ExperimentCase>();
var algorithmComparisonBase = new CaseConfiguration(
    AlgorithmKind.Pso,
    ProblemKind.Sphere,
    Dimension: 5,
    PopulationSize: 20,
    MaxIterations: 20,
    LowerBound: -5,
    UpperBound: 5);
#region algorithm-variants
foreach (var algorithm in new[] { AlgorithmKind.Pso, AlgorithmKind.Bat })
{
    var configuration = algorithmComparisonBase with { Algorithm = algorithm };
    var caseId = $"algorithm-{algorithm.ToString().ToLowerInvariant()}-sphere";
    algorithmCases.Add(CreateCase(caseId, configuration, repetitions));
}
#endregion

await ExperimentRunner.RunAsync(
    new ExperimentDefinition(algorithmCases),
    executionOptions);
#endregion

#region scenario-comparison
// 固定 PSO 和预算，只改变问题场景；不同场景的边界也作为 Configuration 的一部分。
var scenarioCases = new List<ExperimentCase>();
var scenarioComparisonBase = new CaseConfiguration(
    AlgorithmKind.Pso,
    ProblemKind.Sphere,
    Dimension: 5,
    PopulationSize: 20,
    MaxIterations: 20,
    LowerBound: -5,
    UpperBound: 5);
#region scenario-variants
foreach (var (problem, lowerBound, upperBound) in new[]
{
    (ProblemKind.Sphere, LowerBound: -5d, UpperBound: 5d),
    (ProblemKind.Rastrigin, LowerBound: -5.12d, UpperBound: 5.12d),
})
{
    var configuration = scenarioComparisonBase with
    {
        Problem = problem,
        LowerBound = lowerBound,
        UpperBound = upperBound,
    };
    var caseId = $"scenario-pso-{problem.ToString().ToLowerInvariant()}";
    scenarioCases.Add(CreateCase(caseId, configuration, repetitions));
}
#endregion

await ExperimentRunner.RunAsync(
    new ExperimentDefinition(scenarioCases),
    executionOptions);
Console.WriteLine("Four batches saved: single 1 Case/3 runs; grid 4/12; algorithms 2/6; scenarios 2/6.");
#endregion

#region factory
// Factory 为每个 RunGroup 创建独占的 Problem、Optimizer 和 RunOptions。
static ExperimentCase<CaseConfiguration> CreateCase(
    string caseId,
    CaseConfiguration configuration,
    int repetitions)
{
    return new ExperimentCase<CaseConfiguration>(
        caseId,
        configuration,
        repetitions,
        static (caseConfiguration, _) => CreateGroup(caseConfiguration),
        conditions: CreateConditions(configuration));
}

#region group-setup
static ExperimentGroupSetup CreateGroup(CaseConfiguration configuration)
{
    // 这三个对象以及 Initializer 都在每次 factory 调用中重新创建。
    var problem = CreateProblem(configuration);
    var optimizer = CreateOptimizer(configuration);
    var runOptions = new OptimizationRunOptions(
        StoppingConditions.MaxIterations(configuration.MaxIterations))
    {
        // 教程只演示最终结果；轨迹采集属于另一个独立选择。
        Trace = OptimizationTraceOptions.None,
    };
    return new ExperimentGroupSetup(problem, optimizer, runOptions);
}
#endregion

#region problem-setup
static ContinuousProblem CreateProblem(CaseConfiguration configuration)
{
    return new ContinuousProblem(
        configuration.Dimension,
        CreateObjective(configuration.Problem),
        CandidateRepairs.Clamp(configuration.LowerBound, configuration.UpperBound));
}
#endregion

#region optimizer-setup
static IOptimizer CreateOptimizer(CaseConfiguration configuration)
{
    var initializer = new RandomPositionInitializer(
        configuration.LowerBound,
        configuration.UpperBound);

    // 这里只覆盖 PopulationSize；其他算法选项保留库默认值，未放入 CaseConfiguration。
    return configuration.Algorithm switch
    {
        AlgorithmKind.Pso => new PsoOptimizer(
            initializer,
            CreatePsoOptions(configuration)),
        AlgorithmKind.Bat => new BatOptimizer(
            initializer,
            CreateBatOptions(configuration)),
        _ => throw new ArgumentOutOfRangeException(nameof(configuration), configuration.Algorithm, null),
    };
}
#endregion

static PsoOptimizerOptions CreatePsoOptions(CaseConfiguration configuration) => new()
{
    PopulationSize = configuration.PopulationSize,
};

static BatOptimizerOptions CreateBatOptions(CaseConfiguration configuration) => new()
{
    PopulationSize = configuration.PopulationSize,
};

#region case-conditions
// 工厂和条件都使用相同的选项构造函数，record 的默认 ToString 包含未覆盖的默认参数。
static IReadOnlyDictionary<string, object?> CreateConditions(CaseConfiguration configuration) =>
    new Dictionary<string, object?>
    {
        ["algorithm"] = configuration.Algorithm,
        ["problem"] = configuration.Problem,
        ["dimension"] = configuration.Dimension,
        ["population_size"] = configuration.PopulationSize,
        ["max_iterations"] = configuration.MaxIterations,
        ["lower_bound"] = configuration.LowerBound,
        ["upper_bound"] = configuration.UpperBound,
        ["initializer"] = "Uniform(lower_bound, upper_bound)",
        ["repair"] = "Clamp",
        ["algorithm_options"] = configuration.Algorithm switch
        {
            AlgorithmKind.Pso => CreatePsoOptions(configuration),
            AlgorithmKind.Bat => (object)CreateBatOptions(configuration),
            _ => throw new ArgumentOutOfRangeException(nameof(configuration)),
        },
        ["trace_mode"] = OptimizationTraceMode.None,
    };
#endregion
#endregion

static async Task RunMergeDemo(ExperimentOutputOption output)
{
    var configuration = new CaseConfiguration(
        AlgorithmKind.Pso, ProblemKind.Sphere, Dimension: 2, PopulationSize: 20,
        MaxIterations: 10, LowerBound: -5, UpperBound: 5);
    var firstSeed = 1;
    foreach (var count in new[] { 30, 70 })
    {
        var previousBatches = Directory.Exists(output.OutputTarget)
            ? Directory.GetDirectories(output.OutputTarget)
            : [];
        await ExperimentRunner.RunAsync(
            new ExperimentDefinition([CreateCase("merge-pso-sphere", configuration, count)]),
            new ExperimentExecutionOptions(output)
            {
                GlobalMaxConcurrency = 2,
                Seeds = Enumerable.Range(firstSeed, count).Select(static seed => (ulong)seed).ToArray(),
            });
        var batch = Directory.GetDirectories(output.OutputTarget).Except(previousBatches, StringComparer.Ordinal).Single();
        Console.WriteLine($"Merge batch ({count} runs): {batch}");
        firstSeed += count;
    }
}

#region objectives
// Objective 只评价位置；边界恢复由 CreateProblem 组合的 Clamp Repair 负责。
static IObjectiveFunction CreateObjective(ProblemKind problem)
{
    return problem switch
    {
        ProblemKind.Sphere => new SphereObjective(),
        ProblemKind.Rastrigin => new RastriginObjective(),
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null),
    };
}

namespace Anastasya.Metaheuristics.ExperimentTutorial
{
    /// <summary>计算位置平方和的 Sphere 最小化目标。</summary>
    file sealed class SphereObjective : IObjectiveFunction
    {
        /// <summary>返回位置分量平方和。</summary>
        public double Evaluate(ReadOnlySpan<double> position)
        {
            var result = 0.0;
            foreach (var value in position)
            {
                result += value * value;
            }

            return result;
        }
    }

    /// <summary>计算常见 Rastrigin 函数的最小化目标。</summary>
    file sealed class RastriginObjective : IObjectiveFunction
    {
        /// <summary>返回 Rastrigin 函数值。</summary>
        public double Evaluate(ReadOnlySpan<double> position)
        {
            var result = 10.0 * position.Length;
            foreach (var value in position)
            {
                result += (value * value) - (10 * Math.Cos(2 * Math.PI * value));
            }

            return result;
        }
    }
}
#endregion

#region initializer
// Initializer 只从当前 run 传入的 RandomSource 取样，不保存随机状态或使用全局随机流。
namespace Anastasya.Metaheuristics.ExperimentTutorial
{
    /// <summary>按 Case 边界使用当前 run 的随机源写入候选初始位置。</summary>
    file sealed class RandomPositionInitializer : ICandidateInitializer
    {
        private readonly double _lowerBound;
        private readonly double _upperBound;

        /// <summary>保存初始化采样使用的有限有序边界。</summary>
        public RandomPositionInitializer(double lowerBound, double upperBound)
        {
            if (!double.IsFinite(lowerBound))
            {
                throw new ArgumentOutOfRangeException(nameof(lowerBound));
            }

            if (!double.IsFinite(upperBound))
            {
                throw new ArgumentOutOfRangeException(nameof(upperBound));
            }

            if (lowerBound > upperBound)
            {
                throw new ArgumentException(
                    "The lower bound cannot exceed the upper bound.",
                    nameof(lowerBound));
            }

            if (!double.IsFinite(upperBound - lowerBound))
            {
                throw new ArgumentException(
                    "The numeric range width must be finite.",
                    nameof(upperBound));
            }

            _lowerBound = lowerBound;
            _upperBound = upperBound;
        }

        /// <summary>从当前 run 的随机源采样一个边界内的初始位置。</summary>
        public void Initialize(Span<double> position, RandomSource random)
        {
            if (_lowerBound == _upperBound)
            {
                position.Fill(_lowerBound);
                return;
            }

            random.Fill(position, _lowerBound, _upperBound);
        }
    }
}
#endregion

#region configuration
namespace Anastasya.Metaheuristics.ExperimentTutorial
{
    /// <summary>可在教程中比较的连续优化算法。</summary>
    file enum AlgorithmKind
    {
        Pso,
        Bat,
    }

    /// <summary>可在教程中比较的连续问题场景。</summary>
    file enum ProblemKind
    {
        Sphere,
        Rastrigin,
    }

    #region configuration-model
    /// <summary>描述一个不可变的实验 Case 条件。</summary>
    file sealed record CaseConfiguration(
        AlgorithmKind Algorithm,
        ProblemKind Problem,
        int Dimension,
        int PopulationSize,
        int MaxIterations,
        double LowerBound,
        double UpperBound);
    #endregion
}
#endregion
