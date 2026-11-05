---
uid: user-guide
---

# 用户使用手册

本手册面向第一次使用 Metaheuristics.NET 解决优化问题的人。读完后，你应该知道库能解决什么、单次求解从哪里进入、怎样读取结果，以及什么时候需要转向批量实验。

## 这个库解决什么问题

当你可以用一个函数评价“某个 `double` 向量有多好”，但无法直接写出最优向量时，可以使用元启发式算法搜索近似最优解。

以 Sphere 函数为例：输入是位置 `[x₁, x₂, …]`，目标值是各分量平方和。最小值出现在零向量。你负责提供评价函数；Optimizer 负责生成和改进候选；Runner 负责停止、计数、取消和结果汇总。

当前版本适合连续、单目标、同步评价问题。它不承诺找到数学上的全局最优值，也不支持多目标、二进制、排列、远程或 GPU 计算。

## 使用路径

### 求解一次

```text
ContinuousProblem + IOptimizer + OptimizationRunOptions
    → OptimizationRunner.Execute
    → OptimizationRunSummary + optimizer.BestPosition
```

适合求解一个问题、调试 Objective 或查看一次收敛过程。

### 重复实验

```text
ExperimentCase + ExperimentDefinition + ExperimentExecutionOptions
    → ExperimentRunner.RunAsync
    → runs.csv + summary.csv + 可选轨迹
```

适合用多个 seed 重复运行、比较多个配置、限制总并发并汇总统计。

## 第一次运行需要掌握的概念

| 概念 | 你需要决定什么 |
| --- | --- |
| Problem | 候选向量有多少维，以及如何组合 Objective 和可选的 Repair、Constraint。 |
| Objective | 给定一个位置，返回怎样的目标值。 |
| Initializer | 如何使用当前 run 的随机流写入每个初始候选位置。 |
| Optimizer | 使用哪种搜索算法；当前内置实现包括 `BatOptimizer`、`PsoOptimizer`、`FireflyOptimizer` 和 `CuckooOptimizer`。 |
| Stopping Condition | 达到多少迭代、评估、时间或目标值时停止。 |
| Result | 从 Summary 读取目标、迭代和停止原因；从 Optimizer 读取最佳位置。 |

Initializer 是所有内置 Optimizer 的必需依赖。当前库中没有可直接实例化的通用随机 Initializer；调用方需要实现 `ICandidateInitializer`，明确初值的分布。Repair 和 Constraint 是按问题需要组合的可选策略。

## 第一个完整例子

下面是一份可作为顶层 `Program.cs` 编译的单次求解示例：

```csharp
using Anastasya.Metaheuristics.Algorithms.Bat;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Core.Randomness;

var problem = new ContinuousProblem(
    dimension: 2,
    objective: new SphereObjective(),
    repair: CandidateRepairs.Clamp(-5, 5));

var optimizer = new BatOptimizer(
    new UniformInitializer(-5, 5),
    new BatOptimizerOptions { PopulationSize = 40 });
var options = new OptimizationRunOptions(
    StoppingConditions.MaxIterations(100));

var summary = OptimizationRunner.Execute(
    problem, optimizer, options, seed: 20260820);
var bestPosition = optimizer.BestPosition.ToArray();

Console.WriteLine($"Best objective: {summary.BestEvaluation.Objective}");
Console.WriteLine($"Best position: [{string.Join(", ", bestPosition)}]");

file sealed class SphereObjective : IObjectiveFunction
{
    public double Evaluate(ReadOnlySpan<double> position)
    {
        var sum = 0.0;
        foreach (var value in position)
        {
            sum += value * value;
        }

        return sum;
    }
}

file sealed class UniformInitializer : ICandidateInitializer
{
    private readonly double _lowerBound;
    private readonly double _width;

    public UniformInitializer(double lowerBound, double upperBound)
    {
        var width = upperBound - lowerBound;
        if (!double.IsFinite(lowerBound)
            || !double.IsFinite(upperBound)
            || lowerBound > upperBound
            || !double.IsFinite(width))
        {
            throw new ArgumentException("Initializer bounds must define a finite ordered interval.");
        }

        _lowerBound = lowerBound;
        _width = width;
    }

    public void Initialize(Span<double> position, RandomSource random)
    {
        for (var index = 0; index < position.Length; index++)
        {
            position[index] = _lowerBound + (_width * random.NextDouble());
        }
    }
}
```

1. `ContinuousProblem` 组合维度、Sphere Objective 和位置 Repair。
2. `UniformInitializer` 是调用方在示例中实现的策略，只用当前 run 传入的 `RandomSource` 产生 `[-5, 5)` 初值；它不是库的内置契约。`RandomSource` 由 Core 按 `ulong` seed 在 run 内创建，调用方不构造、不替换，也不保存它。
3. `BatOptimizer` 使用 Initializer 创建种群并执行搜索；也可换成 `PsoOptimizer`、`FireflyOptimizer` 或 `CuckooOptimizer`。
4. `OptimizationRunOptions` 组合 Stopping Condition，决定何时停止。
5. `OptimizationRunner.Execute` 用显式 seed 执行一次完整生命周期，并返回 Summary。
6. Summary 保存最佳评估、迭代数和停止原因；最佳位置则从 Optimizer 读取。

`summary.BestEvaluation.Objective` 是最佳目标值。最佳位置仍存放在 Optimizer 的可复用工作区，因此示例在 `Execute` 返回后立即调用 `ToArray()` 保存副本；精确生命周期见生成式 API Reference 中的 `IOptimizer.BestPosition`。内置算法和 Experiment 组装的项目级示例见 [`Program.cs`](../../examples/Metaheuristics.Examples/Program.cs)。

运行完整示例：

```powershell
dotnet run --project examples/Metaheuristics.Examples/Metaheuristics.Examples.csproj --configuration Release
```

## 常见变化

### 最大化

创建 Problem 时选择 `OptimizationDirection.Maximize`。Objective 仍只负责计算数值，比较方向由 Problem 决定。

### 改变位置范围或恢复策略

通过 `CandidateRepairs` 选择 Clamp、Reflect 或 RandomReset，并把策略传给 `ContinuousProblem`。两端边界必须同为标量，或同为与 Position 等长的逐维向量；混合标量/向量端点由调用方按领域语义显式转换。算法不读取上下界；Initializer 写入初值后以及算法修改位置后，都会调用 Repair。

未提供 Repair 时使用 `[0, 10]` Clamp。`DoNothing` 表示调用方自己承担位置合法性和数值后果，不是推荐的默认配置。

### 增加约束

实现 `IConstraint` 返回非负违背量：零表示满足，大于零表示违反。候选比较先考虑可行性，再比较违背量，最后才比较目标值。

### 理解 NaN 与 Infinity

Objective 可以返回有限值或正负 Infinity；Infinity 会按最小化/最大化方向正常排序。Objective 返回 `NaN` 会立即失败，因为它不能形成可靠顺序。

Constraint 可以返回非负有限值或 `+Infinity`；后者表示无界的不可行程度。负值、`-Infinity` 和 `NaN` 都是无效结果。这里的规则只约束评价结果，不会让 Core 扫描或修复候选位置。

Experiment 的目标统计可能无法定义：样本同时含正负 Infinity 时均值无定义，偶数样本的两个中间值为相反 Infinity 时中位数无定义，单样本或多样本含任意 Infinity 时样本标准差无定义。内部用 null 表示这些量，CSV 留空；有样本时最小值和最大值始终保留。读取时保留缺失值，不能用零或 NaN 代替。

### 改变停止方式

`StoppingConditions` 可以按最大迭代、最大评估、时限或目标值停止，也可以用 `Any` 组合多个条件。停止检查发生在初始化完成后和每次完整算法迭代后。

目标阈值接受正负 Infinity、拒绝 `NaN`，比较方式与 Problem 的优化方向一致。

### 保持可复现

每次运行都传入显式 `ulong` seed。Initializer 和 Repair 从当前 run 的 `RandomSource` 参数取样；不要在 Objective、Constraint、Initializer、Repair 或 Optimizer 中使用 `Random.Shared`、当前时间或跨运行共享的随机状态。需要高吞吐时，对 `Span<ulong>` 或 `Span<double>` 使用 `RandomSource.Fill`；有界整数使用 `NextInt`，标准正态使用 `StandardNormal.Sample`/`StandardNormal.Fill`。

## 使用 Experiments 组织重复实验

元启发式算法的一次运行会受到随机取样的影响。即使问题和算法参数相同，换一个 seed，也可能得到不同的解。因此，比较实验通常需要区分两件事：**改变实验条件**，以及**在同一条件下重复运行**。

Experiments 用 Case 表示一组固定条件，用 run 表示这些条件下的一次完整求解。例如，固定 PSO、Sphere、问题维度、种群大小和停止预算，使用三个 seed 求解，得到的是一个 Case 的三次 run。改用另一种种群大小，就建立另一个 Case。一个 Experiment 将这些 Case 放在一起执行，并分别收集结果。

```text
Experiment
  ├─ Case A：PSO / Sphere / 种群 20
  │    ├─ run 0：seed 10001
  │    ├─ run 1：seed 10002
  │    └─ run 2：seed 10003
  └─ Case B：PSO / Sphere / 种群 40
       ├─ run 0：seed 10001
       ├─ run 1：seed 10002
       └─ run 2：seed 10003
```

代码中由 `ExperimentDefinition` 描述实验包含哪些 Case，再由 `ExperimentRunner.RunAsync` 执行这份定义；本手册用 Experiment 称呼这一批实验。

下面先完成一个 Case 的定义、执行和结果读取，再扩展到参数网格、算法比较和场景比较。示例共用一个[可运行项目](../../examples/Metaheuristics.ExperimentTutorial/Metaheuristics.ExperimentTutorial.csproj)；片段按主题展示其中的代码，完整声明和辅助方法见 [Program.cs](../../examples/Metaheuristics.ExperimentTutorial/Program.cs)。Experiments 建立在前面的单次运行模型之上，问题、初始化、Repair 和算法仍由调用方提供。

### 用配置描述实验条件

在创建 Case 之前，先确定哪些条件需要被记录和比较。本例使用一个不可变 record，将算法、问题及其参数放在一起：

[!code-csharp[实验条件](../../examples/Metaheuristics.ExperimentTutorial/Program.cs#configuration-model)]

这里的 `CaseConfiguration` 完全由调用方定义。`AlgorithmKind` 在教程中包含 `Pso` 和 `Bat`，`ProblemKind` 包含 `Sphere` 和 `Rastrigin`。这些选择只是本例表达实验条件的方式；库不要求使用这些枚举或属性，也不要求配置实现任何接口。

例如，下面的值描述“在二维 Sphere 上使用种群为 20 的 PSO，最多迭代 10 次，边界为 [-5, 5]”：

[!code-csharp[一个具体配置](../../examples/Metaheuristics.ExperimentTutorial/Program.cs#single-configuration)]

`TConfiguration` 就是这个配置的类型。在本例中，后面创建的 Case 是 `ExperimentCase<CaseConfiguration>`；换成自己的领域配置时，使用 `ExperimentCase<MyConfiguration>` 即可。泛型让创建组件的代码直接收到正确类型的配置，无须转成字符串或通用对象后再解释字段。不同配置类型的 Case 仍能通过共同的 `ExperimentCase` 基类放进同一个实验。

配置及其中共享的数组、集合和领域数据应在执行期间保持不可变。Case 不会深拷贝配置对象，多个执行组可能同时读取这些数据；具体引用语义见[开发者手册](../architecture/developer-guide.md#配置与执行组件)。

### 从配置创建执行组件

配置描述实验条件，实际执行还需要 Problem、Optimizer 和 `OptimizationRunOptions`。本例通过一个工厂方法把配置转换成这些组件：

[!code-csharp[创建执行环境](../../examples/Metaheuristics.ExperimentTutorial/Program.cs#group-setup)]

`CreateProblem` 按 `Dimension` 和 `Problem` 创建问题，并用上下界构造 Clamp Repair。`CreateOptimizer` 根据 `Algorithm` 选择 PSO 或 Bat，将 `PopulationSize` 传给算法 Options，并创建使用相同边界的随机 Initializer。两个方法的完整代码都在教程源码中。Initializer 从当前 run 提供的 `RandomSource` 取样，使每次运行的随机状态由计划 seed 决定。

配置能描述多少实验条件，取决于调用方放进了哪些内容。教程从实际采用的算法 Options 读取参数及默认设置，连同问题、边界和预算写入条件 map。`TConfiguration` 负责构造组件，条件 map 负责保存说明；调用方要保证两者一致，并保留代码版本和运行环境。

工厂存在的原因是执行状态隔离。Optimizer 保存种群和工作缓冲区，计算时会修改它们；并发运行不能共享同一个可变实例。Runner 按执行组（RunGroup）请求工厂创建独占的环境，组内顺序运行可以复用其工作区。先使用默认的一个 Group 即可；需要控制并行度时，再阅读下面的[执行组与并发](#执行组与并发)。

### 声明并执行一个 Case

先指定本地输出位置。执行选项的构造器要求一个输出配置，教程在同一根目录下为每段执行建立独立批次：

[!code-csharp[输出选项](../../examples/Metaheuristics.ExperimentTutorial/Program.cs#output-options)]

再确定重复次数、seed 和全局并发上限。教程的各段实验共用以下三个 seed：

[!code-csharp[执行选项](../../examples/Metaheuristics.ExperimentTutorial/Program.cs#execution-options)]

Case 的第 `0`、`1`、`2` 次运行分别使用列表中对应的 seed。不同 Case 的相同 repetition 使用同一个 seed，便于关联实验记录。显式列表必须覆盖所有 Case 中最大的重复次数；未提供列表时，Runner 从 `BaseSeed` 派生序列，默认起点为 `0`。更多复现条件见[重复与随机性](#重复与随机性)。

将配置、重复次数和工厂放在一起，就定义了一个 Case：

[!code-csharp[定义 Case](../../examples/Metaheuristics.ExperimentTutorial/Program.cs#case-definition)]

`id` 用于在定义和结果之间识别这个 Case，在同一个实验内必须唯一。库将它视为一个标识，不解析其中的算法名称或参数。`configuration` 保存刚才的配置；工厂 lambda 的第一个参数会收到这个配置，第二个参数是当前执行组的上下文，本例用 `_` 忽略它。

`repetitions` 指定要进行多少次完整求解。本例设为 `3`，因此同一个配置会运行三次；每次运行最多迭代 `10` 次，这是前面的 `MaxIterations` 决定的。重复次数与算法迭代次数属于不同层次。

最后，将 Case 放入 `ExperimentDefinition`，交给 Runner 执行：

[!code-csharp[执行实验](../../examples/Metaheuristics.ExperimentTutorial/Program.cs#execute-experiment)]

声明 Case 和定义时不会启动优化；`RunAsync` 准备输出后才创建执行环境。直接 await 这个返回 Task 的入口，等待计算和文件收尾结束。这里省略了 `runGroupCount`，默认只有一个 Group，因此三次 run 顺序执行；全局上限为 `2` 时也沿用这个分组。

### 保存与读取实验结果

在配置的输出根目录下，每次执行建立一个新批次；各 Case 有独立目录：

```text
输出根目录/
  batch-261105-120000/
    case-…/
      runs.csv
      summary.csv
      traces/run-000000.csv
```

runs.csv 保存逐 run 明细，summary.csv 保存当前 Case 的汇总，轨迹文件由明细的 trace_file 字段定位。文件包含批次、Case、repetition、Group 和完整 seed，移动明细文件后仍能识别来源；CSV 按提交顺序写入，分析时按 repetition_index 排序即可恢复计划顺序。

条件 map 与两个主文件一起保存。教程从实际配置和算法 Options 取得需要记录的值：

[!code-csharp[实际条件](../../examples/Metaheuristics.ExperimentTutorial/Program.cs#case-conditions)]

条件键直接作为列名，值默认调用 ToString，null 留空；中文、逗号、引号和换行会进行 CSV 转义。Case 构造时复制键值关联，准备阶段转换一次文本，执行期间应保持值对象稳定。名称只是一个普通条件字段，库不会从 CaseId 解析配置。完整表头与保留名称见 [SPEC-0016 Plan](../specs/SPEC-0016-experiment-csv-results/plan.md#文件布局与格式)。

首先读取状态和实际样本数，再解释统计值。目标值的均值、中位数、极值和样本标准差使用成功且最终解可行的 run；迭代数、评价次数和耗时使用全部成功 run，包括不可行解。各指标都有自己的 sample_count。汇总还给出成功且可行、成功但不可行的数量，以及以成功数量为分母的可行率。Succeeded 表示求解正常结束，是否满足约束应检查 is_feasible；达到目标精度还需结合 termination_reason 和评价值。

无样本时 sample_count 为零，统计字段留空；单样本标准差也留空，多个相同有限样本的标准差为零。Infinity 仍属于目标样本，可能让部分统计无定义，应将空字段保留为缺失值。规则见[NaN 与 Infinity](#理解-nan-与-infinity)、[统计范围](../specs/SPEC-0016-experiment-csv-results/spec.md#fr-008统计口径)及[单样本标准差](../specs/SPEC-0017-single-sample-standard-deviation/spec.md)。

库生成的时间字段统一为毫秒、三位小数，`0.000` 是有值。内部统计继续使用原始 ticks，因此不能从已经舍入的 runs.csv 耗时精确反算标准差。seed 是完整十进制整数，读取时用文本或支持完整 ulong 的整数类型。

SavePosition 默认开启，成功 run 的 position 是经过 CSV 转义的 JSON 数组；关闭时省略此列。缺失位置留空，数组中的 NaN、Infinity 和 -Infinity 使用同名 JSON 字符串。TraceOptions 控制采集，SaveTrace 独立控制保存；开启保存且成功 run 有采样点时，才生成对应轨迹文件。位置和轨迹在下一次 Reset 或重建之前读取并提交，不会随已完成 run 数量累计在实验对象中。

运行下文完整教程后，可用 Python 标准库读取一个 Case：

```python
import csv
import json
from pathlib import Path

root = Path(".artifacts/experiment-tutorial")
path = next(path for batch in sorted(root.rglob("batch-*"))
            for path in batch.glob("case-*/runs.csv"))
with path.open(encoding="utf-8", newline="") as file:
    runs = list(csv.DictReader(file))
with path.with_name("summary.csv").open(encoding="utf-8", newline="") as file:
    summary = next(csv.DictReader(file))
row = runs[0]
position = [float(value) for value in json.loads(row["position"])] if row.get("position") else None
sd = float(summary["objective_standard_deviation"]) if summary["objective_standard_deviation"] else None
print(row["batch_id"], row["case_id"], row["seed"], position, sd)
```

明细每个 run 结束后提交有限字节缓冲，Case 收尾时排空并生成一次汇总。正常完成与协作取消会写完余量。进程意外退出时，外部工具只能使用引号外以 LF 结束的完整记录；末尾可能存在半条记录或未完成的 UTF-8 字符，轨迹和汇总也可能未完成。[read_results.py](../../examples/Metaheuristics.ExperimentTutorial/read_results.py) 包含按完整字节边界读取的示例；格式与恢复边界见 [SPEC-0016 Plan](../specs/SPEC-0016-experiment-csv-results/plan.md#文件写入与中断边界)。

### 合并不同批次的原始样本

需要把 30 次与 70 次运行合起来分析时，先确认实际条件一致，再读取两个批次的原始明细。教程提供相同条件的演示：

```powershell
dotnet run --project examples/Metaheuristics.ExperimentTutorial/Metaheuristics.ExperimentTutorial.csproj --configuration Release -- --merge-demo .artifacts/experiment-merge
$batches = (Get-ChildItem .artifacts/experiment-merge -Directory -Filter 'batch-*').FullName
python examples/Metaheuristics.ExperimentTutorial/read_results.py @batches --case-id merge-pso-sphere
```

读取脚本保留 batch_id、case_id、repetition_index 和 seed 来源，从成功且可行的原始目标样本重算统计。同名 Case 需要核对条件，重复 seed 的含义由分析目的决定；不能把两个批次的均值和标准差当原始样本拼接。这个脚本在目标样本全部有限时计算均值和标准差，含 Infinity 的样本仍保留；相应扩展实数统计应按前述规则另行处理。

### 展开参数网格

现在可以保持执行与读取方式不变，只扩展 Case 的集合。参数网格由调用方展开：每个参数组合对应一个配置和一个 Case，同一个工厂负责将这些配置转换成实际组件。

下面固定 PSO、Sphere 和维度 `2`，扫描种群大小 `20/40` 与迭代上限 `10/20`：

[!code-csharp[展开参数组合](../../examples/Metaheuristics.ExperimentTutorial/Program.cs#grid-expansion)]

两组参数各有两个取值，因此这里得到四个 Case；每个 Case 重复三次，共有十二个 run。`CreateCase` 是教程中封装前面 Case 构造语句的辅助方法，没有额外的参数搜索协议。将 `gridCases` 传给 `new ExperimentDefinition(gridCases)` 后，仍使用同一个 `ExperimentRunner.RunAsync` 执行。

每个 Case 的条件 map 同时保存对应参数。标识中包含参数名称只是为了方便阅读，后续分析应读取实际条件列。

### 比较不同算法

算法比较也使用多个 Case。先固定问题场景，再改变算法选择。本例将 Sphere、维度 `5`、种群 `20`、迭代上限 `20` 和边界 `[-5, 5]` 保存在 `algorithmComparisonBase` 中，只替换 `Algorithm`：

[!code-csharp[改变算法](../../examples/Metaheuristics.ExperimentTutorial/Program.cs#algorithm-variants)]

工厂据此创建不同 Optimizer，结果仍按各自 Case 收集。相同 repetition 的 seed 虽然对齐，不同算法取随机数的次数和顺序可能不同；这不保证它们实际消费相同的随机序列。

预算的选择也要对应比较目的。相同的种群与迭代上限不意味着相同的目标评估次数，不能据此直接得出算法效率结论。若关心固定评估预算下的解质量，应选择对应停止条件，并检查明细中的 evaluations。停止条件在初始化和完整迭代边界检查，因此评估预算也可能在一次迭代内被跨过。教程展示的是比较实验的组装方式，算法优劣需要另行设计可比的实验。

### 比较不同问题场景

场景比较将变化点移到问题一侧。本例保持 PSO、维度和预算一致，在 `scenarioComparisonBase` 的基础上分别选择 Sphere 与 Rastrigin，并给出各自边界：

[!code-csharp[改变问题场景](../../examples/Metaheuristics.ExperimentTutorial/Program.cs#scenario-variants)]

问题类型和边界一起进入配置，使初始化范围与 Repair 使用相同的场景定义。若还要比较维度或领域数据集，也应为每一种固定条件建立独立 Case。

场景变化后，目标值的尺度、最优值和搜索范围都可能变化。某个场景中的均值较大，不一定说明算法更不稳定。分析跨场景表现时，应先明确各场景的质量标准或归一化方式，再比较重复运行的分布与成功数量。Experiments 分别给出 Case 统计，不把不同场景的目标值合并成一个总体均值。

### 重复与随机性

一个 repetition 对应一个独立的运行 Context、随机源和评估计数。即使顺序运行复用了同一个 Optimizer 的数组，算法也必须在每次开始时重置搜索状态。调用方的 Objective、Initializer 和 Repair 同样不能把上一次运行的可变状态带入下一次。

seed 根据实验计划中的 repetition 下标确定，不根据实际完成顺序确定。改变执行组拆分或全局并发上限，不应改变同一 repetition 的 seed。显式 seed 列表在启动时复制所需前缀，可从明细的 repetition_index 和 seed 检查计划。

复现实验还要求保留配置、组件选择以及相同的库版本、运行时和执行设置。自定义组件应使用当前 run 提供的随机源，不要使用 `Random.Shared`、当前时间播种或跨运行共享的随机流。一个 seed 标识一次计划运行；它不能单独代替完整的实验条件。

### 执行组与并发

Case 是比较和统计的单位，RunGroup 是执行环境的复用单位。一个 Group 内的 run 顺序执行，共享这套环境的物理工作区；不同 Group 使用独立的 Problem、Optimizer 和 RunOptions，可以并发执行。改变 Group 数量改变的是任务拆分与资源使用，同一个 Case 的配置和计划 seed 保持不变。

Case 的 `runGroupCount` 默认为 `1`。希望同一 Case 的重复运行也有并行机会时，可以在创建 Case 时增大它，但不能超过重复次数。例如，五次 run 分成两个 Group，分别执行 repetition `0、1、2` 和 `3、4`。这需要两套独立执行环境，而不是让同一个 Optimizer 同时处理两次运行。

`GlobalMaxConcurrency` 决定整个实验最多同时执行多少个 Group，默认使用逻辑处理器数量。它是全局上限，不是每个 Case 都能使用的并发配额。只有一个 Group 时，增大全局上限不会让组内并行；Group 很多时，上限又可以限制同时占用的 CPU 和工作区。

因此，先用默认 Group 数完成正确的实验，再结合每套工作区的内存、目标函数的内部并行和可用资源调整。Group 数量增加会增加整个实验期间的组件创建次数，是否缩短总耗时需要测量。工厂可能并发调用，必须始终返回当前 Group 独占的组件；Group 上下文和内部调度的详细说明见[开发者架构手册](../architecture/developer-guide.md#工厂与环境隔离)。

### 失败、取消与部分结果

实验输入错误与运行失败发生在不同阶段。无效的并发上限、重复的 CaseId 或不足的 seed 列表会在相应入口直接抛出异常。执行阶段的组件创建和求解异常写入 runs.csv；`RunAsync` 正常完成后，仍需检查 summary.csv 状态计数与逐 run 记录。

一次 run 失败时，已经完成的结果保留。Runner 停止使用当前环境，如果该 Group 还有剩余 run 且实验未取消，就重新请求工厂创建环境后继续。如果首次创建环境失败，该 Group 的全部 run 记为失败；如果重建失败，尚未执行的部分记为失败。其他 Group 可以继续执行。这个边界意味着，“丢掉一个失败 run 后继续”依赖工厂能重新创建有效环境，不能假定任意错误都只影响一个 run。

通过 `RunAsync` 的取消令牌请求停止时，Runner 保留已经完成的结果，停止领取新 Group，并协作取消运行中的求解。因取消退出的 run 标为 `Canceled`，尚未开始的 run 标为 `NotStarted`。输入有效且启动前已经取消时，不调用工厂，仍写出全部 NotStarted 明细和汇总。取消无法强行打断任意用户代码；取消异常的准确识别规则及环境重建边界见[开发者架构手册](../architecture/developer-guide.md#结果失败与取消)。

### 保存错误与生命周期

输出准备、写入或关闭失败会直接传播。保存错误发生后，Runner 停止投放并协作取消其他工作，等待 Worker 退出；不会将它记成算法失败或通过重建优化器重试。已经完整收尾的 Case 文件仍可使用。Case 只持有统计所需的计数和标量样本，汇总保存后释放；精确中位数仍需要随样本量增长的标量存储。完整实验计时应包含保存成本，单次 Duration 只覆盖 Core 执行。

### 运行完整示例

完整教程依次运行单个 Case、参数网格、算法比较和场景比较：

```powershell
dotnet run --project examples/Metaheuristics.ExperimentTutorial/Metaheuristics.ExperimentTutorial.csproj --configuration Release
```

四段输出的 Case/run 数量分别是 `1/3`、`4/12`、`2/6` 和 `2/6`，合计九个 Case、二十七次 run。先检查这些结构和状态，再查看数值；示例不依赖某个固定目标值判断算法优劣。

这些片段来自同一个可运行源码文件，并非各自独立的程序。仓库 Markdown 中的 `[!code-csharp...]` 会在生成 DocFX 网站时展开；直接阅读源码时可查看完整 [Program.cs](../../examples/Metaheuristics.ExperimentTutorial/Program.cs)，网站生成步骤见 [API Overview](../api/overview.md#生成-api-reference)。

继续阅读时，参数和成员级契约见 [`ExperimentCase<TConfiguration>`](xref:Anastasya.Metaheuristics.Experiments.Configuration.ExperimentCase`1)、[`ExperimentGroupSetup`](xref:Anastasya.Metaheuristics.Experiments.Configuration.ExperimentGroupSetup)、[`ExperimentRunner`](xref:Anastasya.Metaheuristics.Experiments.Execution.ExperimentRunner)、[`ExperimentExecutionOptions`](xref:Anastasya.Metaheuristics.Experiments.Configuration.ExperimentExecutionOptions) 与 [`ExperimentOutputOption`](xref:Anastasya.Metaheuristics.Experiments.Configuration.ExperimentOutputOption) 的 API Reference；运行状态、模块关系和源码入口见[开发者架构手册](../architecture/developer-guide.md#接入-experiments)。

## 替换策略

不需要修改 Core 就能实现自己的：

- `IObjectiveFunction` 和 `IConstraint`；
- `ICandidateInitializer` 和 `ICandidateRepair`；
- `IStoppingCondition`；
- `IOptimizer`。

具体入口关系见 [API Overview](../api/overview.md)。实现策略或新算法前阅读[开发者架构手册](../architecture/developer-guide.md)；参数、异常、所有权和成员生命周期以按 API Overview 中的生成说明构建的 API Reference 为准。
