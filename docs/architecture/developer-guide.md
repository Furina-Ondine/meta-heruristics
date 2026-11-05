---
uid: developer-guide
---

# 开发者架构手册

本手册面向实现新策略、算法或修改现有职责的人。先用[当前系统概览](overview.md)定位职责、数据流与生命周期。持续有效的规则以 [`ENGINEERING.md`](../../ENGINEERING.md) 为准，选择理由以 [ADR 的当前适用部分](../decisions/README.md) 为准，具体功能行为以[经批准且当前适用的 Spec 条款](../specs/README.md) 为准；Implemented 本身不表示所有旧条款仍有效。

## 先选择扩展点

```text
只改变评价             → IObjectiveFunction / IConstraint
只改变初始位置         → ICandidateInitializer
只改变位置恢复         → ICandidateRepair
只改变停止规则         → IStoppingCondition
改变完整搜索过程       → IOptimizer
组织多配置和重复运行   → Experiments 的 typed Case + Group factory
```

Core 定义最小协议和运行生命周期；调用方显式组装策略。不要为扩展建立字符串注册中心、服务定位器或运行时程序集扫描。

## 实现 Objective 或 Constraint

Objective 只根据位置计算目标值，不负责停止、比较、Repair 或随机数。它可以返回有限值或正负 Infinity，但不得返回 `NaN`。Constraint 返回归一化的非负违背量：零表示满足，`+Infinity` 表示无界违背；负值、`-Infinity` 和 `NaN` 违反契约。

所有算法评价候选都必须通过 `OptimizationRunContext.Evaluate`，让执行上下文统一处理计数、取消以及当前公共数值契约。不要直接调用 Problem 或 Objective 绕过 Context。

Core 只在每个策略结果的标量边界验证该数值域，不检查候选位置，也不要求算法或比较器重复验证。Infinity 的排序、停止和跨 run 统计规则见 [ADR-0015](../decisions/0015-ordered-extended-evaluation-values.md)；成员异常见生成式 API Reference，统计未定义条件见当前统计规格。

Objective 和 Constraint 是否能被多个 RunGroup 并发调用由实现者负责。如果共享底层数据，该数据必须不可变或自行同步。

## 实现 Initializer 或 Repair

Initializer 只写入传入的位置并使用运行提供的 `RandomSource`。算法在 Initializer 返回后立即调用 `context.Repair`。`RandomSource` 是 Core 的封闭 `public sealed` 类型；调用方不构造它、不保存它，也不把 `OptimizationRunContext` 带出当前 run。标量入口包括 `NextULong`、`NextDouble` 和 `NextInt`；批量入口只覆盖 `Span<ulong>`、单位 `Span<double>` 和有界 `Span<double>`。有界整数使用 `NextInt`，需要标准正态时使用 `StandardNormal.Sample` 或 `StandardNormal.Fill`。

Repair 拥有自己的边界或其他恢复数据，并通过同一个 run 提供的 `RandomSource` 完成随机恢复。算法和 Problem 不读取这些数据；算法每次修改候选位置后都必须调用 `context.Repair`。向量端点等构造输入应在策略创建时复制和验证，避免在热路径重复处理配置。

外部策略的最小公共 API 测试可以只引用 `Metaheuristics.Core`：实现 `IOptimizer`，在 `ResetForRun` 中通过 `context.Random` 调用自己的 `ICandidateInitializer` 和 `ICandidateRepair`，再用 `context.Evaluate` 评价候选位置，并在 `OptimizationRunner.Execute` 返回后复制 `BestPosition`。使用相同 `ulong` seed 启动两个独立 Optimizer 实例，应得到相同的结果快照；外部程序集无法访问 `RandomSource` 的 internal 构造函数，因此不需要测试专用 factory 或反射。

策略失职造成的位置后果由策略和调用方负责；Core 不重新实现位置合法性判断或静默修复。

## 实现 Stopping Condition

`IStoppingCondition` 接收不可变的 `OptimizationState` 并返回可选停止原因。实现必须可重入，不能保存 run 级可变状态，因为同一实例可能被不同 Group 并发调用。

停止条件观察迭代边界状态。需要更细粒度预算时，应先形成新的公共行为 Spec，而不是从算法内部绕开 Runner。

## 实现 Optimizer

一次单次运行的调用顺序为：

```text
OptimizationRunner.Execute
  → new OptimizationRunContext(ulong seed, cancellation)
  → optimizer.ResetForRun(context)
  → check stop
  → optimizer.Advance()
  → check stop
  → ...
  → OptimizationRunSummary
```

实现必须满足：

- `ResetForRun` 完整覆盖上一 run 的逻辑状态，并产生有效的最佳状态；
- 初次 reset 可以按问题维度分配主要工作区，正常的后续 run 应复用它；
- 每个初始位置以及每次位置修改后调用 `context.Repair`；
- 每次评价只调用 `context.Evaluate`；
- `Advance` 完成一个不可拆分的算法迭代；
- 不使用全局随机流、当前时间播种或跨 run 逻辑状态；
- 不读取 Repair 的边界，不把算法专属表示放进 Core。

`IOptimizer` 拥有种群、临时缓冲区和 `BestPosition`，不保证线程安全。一个实例只能由一个 RunGroup 顺序驱动；执行异常后不得复用。返回的最佳位置是借用工作区而不是快照，精确成员契约见生成式 API Reference。

内置连续算法可以把一批已定义角色的随机样本写入 Optimizer 私有缓冲区，再用 Algorithms 私有 512/256/128 位级联和标量尾部完成连续算术；这不是公共 SIMD 扩展点。每个有效区间必须先完整写入再读取，缓冲区不得跨 Optimizer 或 RunGroup 共享；批量化不得越过实际的 Initializer、Repair、Evaluate、选择或 best 更新边界。当前 Bat、Cuckoo、PSO 和 Firefly 的具体布局、轨迹变化和性能证据见 [SIMD 联合规格](../specs/simd-review.md)。

至少覆盖固定 seed、最小化/最大化、约束比较、取消、并发隔离、异常后不复用以及工作区复用测试。性能主张必须同时给出改动部分和代表性完整任务的 BenchmarkDotNet 证据；连续读入、计算并最终写回的热路径按完整数据流计量，不能用其中一个子表达式代替整次操作。

## 接入 Experiments

Experiments 把一组优化配置组织成可以重复执行、并发调度和比较结果的实验。它在 Core 的单次运行能力之上增加了实验编排：确定每次运行的 seed，把重复运行分配给隔离的执行环境，按稳定身份保存逐 run 文件并计算 Case 汇总。一次运行内部如何初始化、推进和停止，仍由 Core 与 Optimizer 协作完成。

调用方保留对实验含义的控制：选择问题与算法，定义要比较的配置，并说明如何根据配置创建执行组件。Experiments 不解释业务参数，也不根据算法名称寻找实现。因此它只依赖 Core；内置算法、自定义算法和领域模型都可以在调用方的工厂中组装，不需要成为 Experiments 的依赖。开始编写实验的完整过程见[用户手册](../guides/user-guide.md#使用-experiments-组织重复实验)，本节进一步说明这些接口背后的边界和生命周期。

```text
调用方：定义配置，提供创建执行组件的工厂
                      |
                      v
Experiments：规划 run、seed 与 Group，调度执行
                      |
              通过工厂取得隔离环境
                      |
                      v
Core：驱动每个 run 的 Reset、迭代和停止
                      |
                      v
Experiments：提交当前 run 输出，累计必要标量并保存汇总
                      |
                      v
调用方：读取文件，解释条件并开展比较分析
```

### 配置与执行组件

一个 Case 表示一组固定的实验条件，以及在这些条件下要进行多少次独立运行。问题维度、种群大小、算法参数和停止预算通常都属于这些条件，但库不要求它们实现统一的配置接口。调用方可以按自己的业务定义 `TConfiguration`，再用 `ExperimentCase<TConfiguration>` 将配置与创建工厂放在一起。

例如，一个简单实验可以只把需要变化的条件写成：

```csharp
record SearchConfiguration(
    int Dimension,
    int PopulationSize,
    int MaxIterations);
```

在对应工厂中，`Dimension` 用来创建问题，`PopulationSize` 用来创建算法选项，`MaxIterations` 用来创建停止条件。配置本身不会启动优化，也不持有正在搜索的种群。若要比较不同种群大小，调用方先生成多个配置并为它们创建 Case；Runner 不会把某个配置解释成参数网格。

这种分工也说明了配置中可以放什么。不可变的参数、算法 Options 和共享问题数据都可以作为定义的一部分；随 run 改变的搜索状态应留在执行组件中。并非所有条件都必须写成配置属性：工厂可以固定使用某个目标函数、Repair 或默认选项。不过，这些固定选择也是实验条件的一部分。只检查 `TConfiguration`，无法自动得知工厂代码中固定了什么，更不能据此完整重建实验。

配置在 Case 中按通常的赋值语义保存，没有深拷贝。引用类型配置仍是传入的同一对象；值类型被赋值复制，但其引用成员不会递归复制。`ExperimentDefinition` 复制的是 Case 集合，也不会复制配置对象图。因此，配置及其共享数据应在执行前准备好，执行期间保持不可变；只把属性声明为只读，并不能保证属性指向的数组或其他对象也不可变。

不同 Case 可以使用不同配置类型。例如，PSO 的配置和自定义算法的配置可以同时放进一个实验。非泛型 `ExperimentCase` 为调度器提供共同的标识、重复次数和 Group 数量；具体的 `ExperimentCase<TConfiguration>` 仍保存自己的配置和匹配的工厂。调度器通过共同入口请求创建环境，实际工厂收到的依然是正确的强类型配置。这里不需要先转成字符串或通用字典，再尝试恢复原类型。

### 工厂与环境隔离

Optimizer 拥有种群数组、临时缓冲区和当前最佳位置。这些状态在计算时会改变，同一个实例不能同时驱动多个 run。另一方面，正常的顺序运行可以复用主要数组，只在每次开始时重置逻辑状态。RunGroup 正是这一复用与隔离的范围：一个 Group 使用独占的 Problem、Optimizer 和 RunOptions，组内依次执行自己的 repetition。

调用方通过 `ExperimentGroupFactory<TConfiguration>` 创建这套环境，并以 `ExperimentGroupSetup` 返回。工厂在 Group 第一次实际执行时调用，构造 Case 或生成计划不会提前调用它。不同 Group 的工厂可能并发执行，所以工厂应创建各自独立的组件，不能从闭包中返回同一个可变 Optimizer。不同 Group 只能共享调用方明确提供的不可变底层数据；停止条件也必须遵守其可重入、无 run 级可变状态的 Core 契约。

除了配置，工厂还收到一个 `ExperimentGroupContext`。它描述当前 Group 的稳定计划：所属 Case、Group 编号、repetition 下标及其 seed，并提供整个实验的取消令牌。它让工厂能够识别自己正在为哪一组运行创建环境，但不代表正在执行哪个 run，也不是一个进度游标。

工厂可能为同一个 Group 再次调用。某次运行异常后，旧 Optimizer 的状态已经不再可信，Runner 会在还有剩余 repetition 且未取消时重建整套环境。重建得到新的 Context 对象，但其中仍是该 Group 的**完整原计划**，并非仅列出剩余运行，也不包含重建次数。工厂的职责仍是依据同一配置创建新环境；调用次数既不表示当前 repetition，也不表示切换了实验配置。

同一个 Case 的全部环境，包括不同 Group 和异常后的重建环境，必须保持相同问题维度。Case 首次有效 setup 确立维度；工厂返回后，Runner 会核对维度，出现不一致时按环境创建失败处理。不同维度的场景应分别建立 Case。

这里的环境所有权不包含通用的资源释放协议。`IOptimizer` 不要求实现 `IDisposable`，Runner 丢弃旧环境时也不会调用调用方额外定义的释放方法。需要文件、设备或其他外部资源的自定义组件，不能仅凭 Group 工厂就假定库已经接管了这些资源的生命周期；相关责任需要另行明确。

### 一次 run 的生命周期

Group 环境创建后，Experiments 将其中的组件和当前 repetition 的 seed 交给 `OptimizationRunner.Execute`。Core 为每次调用新建 `OptimizationRunContext` 和 `RandomSource`，再调用 Optimizer 的 `ResetForRun`。新的 run 因而拥有新的随机状态和评估计数，即使 Optimizer 继续使用上次分配的数组，也不会沿用上次运行的逻辑状态。

```text
Group 工厂创建 Problem / Optimizer / RunOptions
  |
  +-> run 0：新 Context -> Reset -> 迭代与停止 -> Summary
  |                                                |
  |                                      读取位置与轨迹，提交 CSV，再累计统计标量
  |
  +-> run 1：新 Context -> Reset -> 迭代与停止 -> Summary
  |
  +-> 继续执行该 Group 的剩余 run
```

`ResetForRun` 不只是清空计数器。它负责重置全部搜索状态，完成初始化、Repair 和初始评估，并在返回前建立有效的最佳位置及评价。之后 Core 在初始化和完整迭代之间检查停止条件，通过 `Advance` 推进算法。算法经 Context 进行 Repair 和评估；Context 负责本次运行的随机源、取消观察和评估计数。这些责任不会因为外面套了一层实验调度而改变，具体实现要求见前面的[Optimizer 章节](#实现-optimizer)。

正常结束时，Core 返回 `OptimizationRunSummary`，其中包含评价、终止原因、迭代数、评估数、耗时、seed 和按配置收集的轨迹。最佳位置仍借用 Optimizer 的工作区，下一次重置或运行异常后就不再有效。Experiments 在进入下一个 run 前核对位置长度、写完轨迹并把明细格式化为 UTF-8 字节，再继续复用环境；位置保存关闭时也不保留位置副本。Context 不应被缓存到下一个 run，也不能在 Group 之间共享；能跨正常 run 复用的是物理工作区，不是随机流、计数或搜索状态。

### 并发与资源的选择

一个 Case 默认只有一个 Group，因此默认在 Case 内顺序完成重复运行；不同 Case 的 Group 仍可以并发。希望同一 Case 的重复运行也并行时，可以增大 `RunGroupCount`。这同时增加了独立执行环境的数量：全部正常执行时，每个 Group 都要创建自己的 Optimizer 和工作区。它不会让一个算法迭代内部自动并行。

例如，一个 Case 有五次重复运行并分成两个 Group，计划会让 Group 0 执行 repetition `0、1、2`，Group 1 执行 `3、4`。明细中的 group_index 相应为 `[0, 0, 0, 1, 1]`。区间连续，大小至多相差一，前面的 Group 接收余数。这样每个 Group 可以独立顺序复用自己的环境，同时结果仍有明确的原始位置。

`GlobalMaxConcurrency` 解决的是另一件事：整个实验同时允许执行多少个 Group，默认取逻辑处理器数量。它不会减少计划中的 Group，也不会合并它们的环境。即使将全局并发度设为一，两个不同 Group 仍分别创建环境；将全局并发度设得很大，也不能使只有一个 Group 的 Case 同时运行多次。

选择 Group 数量时，需要同时考虑可用并行度和每套环境的工作区大小。只增加 Group 而没有可用并发容量，不会增加同时执行的 run，却仍会增加整个实验期间的组件创建次数。选择全局上限时还要考虑目标函数自身是否使用线程或共享外部服务，不能只依据 CPU 数量判断。已有调度比较的配置和证据见 [RunGroup 基准](../benchmarks/run-group-scheduling.md)，具体工作负载的收益仍需实际测量。

当前调度器用固定数量的 Worker Task 领取 Group，Worker 数不超过全局上限和 Group 总数中的较小值。一个 Worker 完整执行所领取的 Group 后，再领取下一个；领取计划时的同步不覆盖优化计算。Group 不是线程，Worker 也不固定属于某个 Case，Runner 不为每个 run 创建一个 Task。计划按 Group 编号在 Case 之间交错，例如 `A:0、B:0、A:1、B:1`，而实际工厂调用和完成顺序会随并发执行变化。

这种变化不应改变 run 的身份或 seed。Runner 在启动调度前先建立共享 seed 序列，再确定分组与稳定的 run 身份。显式 seed 列表必须覆盖最大的 Case 重复次数，启动时会复制所需前缀；没有显式列表时，按 `BaseSeed` 与 repetition 下标派生。不同 Case 的同一下标使用同一个 seed，改变 Group 拆分或并发上限不会改变这一对应关系。整体复现还要求相同库版本、运行时及执行设置，不能将稳定的 seed 排程解释成跨环境数值一致性保证；参见 [ENGINEERING](../../ENGINEERING.md#运行状态与随机性)与当前[随机采样规格](../specs/SPEC-0010-simd-random-sampling/spec.md)。

### 结果、失败与取消

`ExperimentExecutionOptions` 要求提供输出配置；`RunAsync` 返回 `Task`，完成表示执行和必要的保存收尾均已结束。调用方从配置的根目录读取新批次，每个 Case 分别保存 runs.csv、summary.csv 和可选轨迹。明细按提交顺序追加，CaseId、group_index、repetition_index 和 seed 来自唯一计划，不随 Worker 顺序改变。未开始的 run 也保留这些身份字段。

保存与计算的生命周期不同。当前 run 的 Summary、借用位置、轨迹和异常只在处理该 run 时持有。Case 累计器保存状态计数、启动事实、各 Group 的提交进度，以及成功 run 的迭代数、评估数、耗时 ticks；成功且可行的 run 另追加目标值。Case 以同一个锁保护输出、计数、样本和收尾。最后一个正常结束的 Group 可以立即完成该 Case 的汇总，其他 Case 继续执行；协作取消后，由 Runner 收尾尚未完成的 Case。汇总写完即释放样本和文件流，不缓存已完成的完整 run 或批次结果。

精确中位数需要保留标量样本，内存可随当前未完成 Case 的样本量增长。内部统计计算器只计算一次最终统计，CSV 格式化该结果。目标指标使用成功且可行的样本，成本指标使用全部成功样本，并记录各自实际样本数、可行/不可行数量和以成功数为分母的可行率。未定义量写为空字段，单样本标准差留空；Infinity 和抗中间溢出规则见 [SPEC-0016 FR-008](../specs/SPEC-0016-experiment-csv-results/spec.md#fr-008统计口径)、[SPEC-0017](../specs/SPEC-0017-single-sample-standard-deviation/spec.md)及 [ADR-0015](../decisions/0015-ordered-extended-evaluation-values.md)。

任务正常完成仍可能包含计算失败。输入错误及输出准备错误在工厂启动前传播；执行阶段的工厂或 run 普通异常写为 Failed。run 异常后丢弃旧环境，下一 run 通过与初建相同的流程创建 setup。首次创建失败影响整个 Group，重建失败只影响剩余 repetition，已完成记录和其他 Group 保持有效。异常类型与文本写入明细后不再持有异常对象。

只有捕获到 `OperationCanceledException` 且实验令牌已请求取消时，Runner 才按取消处理；令牌未取消时仍记为 Failed。协作取消停止领取新 Group，运行中因取消退出的 run 记为 Canceled，尚未开始的 repetition 补为 NotStarted。工厂中的取消结束该 Group 并保留剩余未开始状态；普通工厂异常即使发生在取消后，仍按 Failed 记录。保存收尾不使用已取消的优化令牌。Core 无法强行打断任意用户代码，Runner 会等待 Worker 退出。

Case 状态由计数与唯一启动事实归纳：没有 Group 启动为 NotStarted；已启动且含 Canceled 或 NotStarted 为 Canceled；否则有 Failed 为 Failed，其余为 Succeeded。启动记录发生在 Worker 通过 Group 入口取消检查后、调用工厂之前，因此工厂取消但没有成功 run 的 Case 仍能识别为 Canceled。

输出是独立的错误边界。轨迹先写完并关闭，再提交引用它的 run 行；同一 Case 复用明细流和有限容量字节缓冲，正常完成或协作取消时排空。保存异常越过计算 catch，停止新任务并协作取消其余工作，等待 Worker 后传播原始主要异常，不转为算法失败或触发重建。清理尝试关闭全部文件，关闭异常不覆盖已有主要异常。计时边界在 Core 返回前结束，格式化、统计和 I/O 不计入单次 Duration；完整实验墙钟应覆盖这些工作。

条件 map 保存调用方明确提供的实际条件。Case 复制关联，准备阶段只转换一次默认 ToString 文本；不会反射配置对象或工厂。完整文件格式、缓冲与进程中断的记录边界见 [SPEC-0016 Plan](../specs/SPEC-0016-experiment-csv-results/plan.md#文件写入与中断边界)，文件所有权决策见 [ADR-0028](../decisions/0028-file-owned-experiment-results.md)。

### 源码阅读入口

可沿配置、计划、计算、提交和汇总阅读实现。以下内部类型用于定位职责；公共参数、异常和成员规则见源码 XML 与 [API Reference](../api/overview.md#运行重复实验)。

| 阅读主题 | 源码入口 | 重点 |
| --- | --- | --- |
| 配置与工厂边界 | [ExperimentCase.cs](../../src/Metaheuristics.Experiments/Configuration/ExperimentCase.cs) | 强类型配置、条件关联、GroupContext 和 GroupSetup |
| 执行与输出输入 | [ExperimentExecutionOptions.cs](../../src/Metaheuristics.Experiments/Configuration/ExperimentExecutionOptions.cs)、[ExperimentOutputOption.cs](../../src/Metaheuristics.Experiments/Configuration/ExperimentOutputOption.cs) | 必需输出、并发及 seed 选项 |
| seed、分组及重建 | [ExperimentRunner.cs](../../src/Metaheuristics.Experiments/Execution/ExperimentRunner.cs)、[RunGroupPlan.cs](../../src/Metaheuristics.Experiments/Execution/RunGroupPlan.cs) | ResolveSeeds / CreatePlans 唯一映射、Worker 和唯一 setup 创建流程 |
| 当前 run | [OptimizationRunner.cs](../../src/Metaheuristics.Core/Execution/OptimizationRunner.cs) | Context、Reset、Advance、停止与 Summary |
| Case 累计及收尾 | [CaseExecution.cs](../../src/Metaheuristics.Experiments/Execution/CaseExecution.cs) | 启动事实、Group offset、统一锁、标量样本与释放 |
| 统计计算 | [ExperimentStatistics.cs](../../src/Metaheuristics.Experiments/Results/ExperimentStatistics.cs) | 内部记录、实际样本数、Infinity、缩放及耗时转换 |
| 文件生命周期 | [CsvExperimentOutput.cs](../../src/Metaheuristics.Experiments/Output/CsvExperimentOutput.cs)、[CsvCaseOutput.cs](../../src/Metaheuristics.Experiments/Output/CsvCaseOutput.cs) | 准备、当前 run 格式化、字节缓冲、轨迹与关闭 |
| 回归证据 | [ExperimentRunnerTests.cs](../../tests/Metaheuristics.Tests/Experiments/ExperimentRunnerTests.cs)、[ExperimentStatisticsTests.cs](../../tests/Metaheuristics.Tests/Experiments/ExperimentStatisticsTests.cs) | 分组、隔离、取消、文件与确定标量样本 |

接入自定义算法通常只需按 Core 接口实现 Optimizer，再在调用方工厂中创建它。若修改库的状态、并发、随机性或结果语义，应按下一节进入完整 SDD。

## 修改现有职责

公共 API、行为、项目职责、策略或执行抽象、状态、随机性、数值语义、性能或跨项目变化必须先建立完整 [change package](../specs/README.md)。Plan 在提出方案前必须调查：

- 当前类型、入口和调用链；
- 其他层是否已有相似概念；
- 新设计替代哪些旧类型、测试和文档；
- Core、Algorithms、Experiments、Examples、Tests、Benchmarks、XML 和用户文档的连带影响；
- 哪些检查位于热路径，以及它们保护哪个库不变量。

职责迁移默认删除失去独立价值的旧入口、转发层和兼容壳。需要保留时必须记录真实消费者、期限和删除条件。

## 项目边界与验证

```text
Algorithms   ──→ Core
Experiments  ──→ Core
Examples     ──→ Core + Algorithms + Experiments
Tests        ──→ Core + Algorithms + Experiments
Benchmarks   ──→ Core + Algorithms
```

完成变更前至少执行：

```powershell
dotnet tool restore
dotnet restore Metaheuristics.NET.slnx --property:NuGetAudit=false
dotnet build Metaheuristics.NET.slnx --configuration Release --no-restore
dotnet test Metaheuristics.NET.slnx --configuration Release --no-build
pwsh ./eng/verify-documentation.ps1
dotnet docfx docfx.json --warningsAsErrors
dotnet format Metaheuristics.NET.slnx --verify-no-changes --no-restore
```

当前项目结构和运行流程见[架构概览](overview.md)，具体类型入口见 [API Overview](../api/overview.md)。
