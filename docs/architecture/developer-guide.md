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

Core 只在每个策略结果的标量边界验证该数值域，不检查候选位置，也不要求算法或比较器重复验证。Infinity 的排序、停止和跨 run 统计规则见 [ADR-0015](../decisions/0015-ordered-extended-evaluation-values.md)；成员异常和 nullable 统计条件见生成式 API Reference。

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

Experiments 把一组优化配置组织成可以重复执行、并发调度和比较结果的实验。它在 Core 的单次运行能力之上增加了实验编排：确定每次运行的 seed，把重复运行分配给隔离的执行环境，并将结果按原计划收集起来。一次运行内部如何初始化、推进和停止，仍由 Core 与 Optimizer 协作完成。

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
Experiments：复制位置，收集运行记录与统计
                      |
                      v
调用方：解释、比较和使用结果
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

同一个 Case 的全部环境，包括不同 Group 和异常后的重建环境，必须保持相同问题维度。结果层按 Case 建立固定维度的位置矩阵；工厂返回后，Runner 会核对维度，出现不一致时按环境创建失败处理。不同维度的场景应分别建立 Case。

这里的环境所有权不包含通用的资源释放协议。`IOptimizer` 不要求实现 `IDisposable`，Runner 丢弃旧环境时也不会调用调用方额外定义的释放方法。需要文件、设备或其他外部资源的自定义组件，不能仅凭 Group 工厂就假定库已经接管了这些资源的生命周期；相关责任需要另行明确。

### 一次 run 的生命周期

Group 环境创建后，Experiments 将其中的组件和当前 repetition 的 seed 交给 `OptimizationRunner.Execute`。Core 为每次调用新建 `OptimizationRunContext` 和 `RandomSource`，再调用 Optimizer 的 `ResetForRun`。新的 run 因而拥有新的随机状态和评估计数，即使 Optimizer 继续使用上次分配的数组，也不会沿用上次运行的逻辑状态。

```text
Group 工厂创建 Problem / Optimizer / RunOptions
  |
  +-> run 0：新 Context -> Reset -> 迭代与停止 -> Summary
  |                                                |
  |                                      复制最佳位置到结果
  |
  +-> run 1：新 Context -> Reset -> 迭代与停止 -> Summary
  |
  +-> 继续执行该 Group 的剩余 run
```

`ResetForRun` 不只是清空计数器。它负责重置全部搜索状态，完成初始化、Repair 和初始评估，并在返回前建立有效的最佳位置及评价。之后 Core 在初始化和完整迭代之间检查停止条件，通过 `Advance` 推进算法。算法经 Context 进行 Repair 和评估；Context 负责本次运行的随机源、取消观察和评估计数。这些责任不会因为外面套了一层实验调度而改变，具体实现要求见前面的[Optimizer 章节](#实现-optimizer)。

正常结束时，Core 返回 `OptimizationRunSummary`，其中包含评价、终止原因、迭代数、评估数、耗时、seed 和按配置收集的轨迹。最佳位置仍借用 Optimizer 的工作区，下一次重置或运行异常后就不再有效。Experiments 因而在进入下一个 run 前复制位置，然后才能继续复用环境。Context 不应被缓存到下一个 run，也不能在 Group 之间共享；能跨正常 run 复用的是物理工作区，不是随机流、计数或搜索状态。

### 并发与资源的选择

一个 Case 默认只有一个 Group，因此默认在 Case 内顺序完成重复运行；不同 Case 的 Group 仍可以并发。希望同一 Case 的重复运行也并行时，可以增大 `RunGroupCount`。这同时增加了独立执行环境的数量：全部正常执行时，每个 Group 都要创建自己的 Optimizer 和工作区。它不会让一个算法迭代内部自动并行。

例如，一个 Case 有五次重复运行并分成两个 Group，计划会让 Group 0 执行 repetition `0、1、2`，Group 1 执行 `3、4`。结果中的 GroupIndex 相应为 `[0, 0, 0, 1, 1]`。区间连续，大小至多相差一，前面的 Group 接收余数。这样每个 Group 可以独立顺序复用自己的环境，同时结果仍有明确的原始位置。

`GlobalMaxConcurrency` 解决的是另一件事：整个实验同时允许执行多少个 Group，默认取逻辑处理器数量。它不会减少计划中的 Group，也不会合并它们的环境。即使将全局并发度设为一，两个不同 Group 仍分别创建环境；将全局并发度设得很大，也不能使只有一个 Group 的 Case 同时运行多次。

选择 Group 数量时，需要同时考虑可用并行度和每套环境的工作区大小。只增加 Group 而没有可用并发容量，不会增加同时执行的 run，却仍会增加整个实验期间的组件创建次数。选择全局上限时还要考虑目标函数自身是否使用线程或共享外部服务，不能只依据 CPU 数量判断。已有调度比较的配置和证据见 [RunGroup 基准](../benchmarks/run-group-scheduling.md)，具体工作负载的收益仍需实际测量。

当前调度器用固定数量的 Worker Task 领取 Group，Worker 数不超过全局上限和 Group 总数中的较小值。一个 Worker 完整执行所领取的 Group 后，再领取下一个；领取计划时的同步不覆盖优化计算。Group 不是线程，Worker 也不固定属于某个 Case，Runner 不为每个 run 创建一个 Task。计划按 Group 编号在 Case 之间交错，例如 `A:0、B:0、A:1、B:1`，而实际工厂调用和完成顺序会随并发执行变化。

这种变化不应改变 run 的身份或 seed。Runner 在启动调度前先建立共享 seed 序列，再确定分组与结果下标。显式 seed 列表必须覆盖最大的 Case 重复次数，启动时会复制所需前缀；没有显式列表时，按 `BaseSeed` 与 repetition 下标派生。不同 Case 的同一下标使用同一个 seed，改变 Group 拆分或并发上限不会改变这一对应关系。整体复现还要求相同库版本、运行时及执行设置，不能将稳定的 seed 排程解释成跨环境数值一致性保证；参见 [ENGINEERING](../../ENGINEERING.md#运行状态与随机性)与当前[随机采样规格](../specs/SPEC-0010-simd-random-sampling/spec.md)。

### 结果、失败与取消

实验结果保留计划顺序，而不采用任务完成顺序。Case 按定义顺序返回，Case 内的运行记录按 repetition 下标返回；即使某个 run 从未开始，它的 CaseId、GroupIndex、repetition 和 seed 也已经确定。内部结果构造器直接使用计划提供的 Group 映射和结果槽，结束时为尚未写入的槽补齐 NotStarted 记录，不在返回结果时重新划分 Group。

位置与运行记录分开存放。成功 run 的 Summary 保留标量结果，最佳位置副本位于 `BestPositionMatrix` 的对应 repetition 行；失败、取消或未开始的 run 没有成功位置。矩阵可能已经建立但尚无成功行，因而读取时仍需检查 `HasPosition`。如果所有环境都未通过创建和维度检查，矩阵为 null。构造完成后的运行记录、位置和集合都是稳定的结果视图，不再依赖 Optimizer 后续的工作区内容。

Case 的描述统计只使用 Succeeded run 的目标值、迭代数、评估数和耗时，状态计数则覆盖全部计划 run。Succeeded 表示计算正常结束，不代表找到的解一定可行，也不代表达到目标精度；目标值统计不会再按约束可行性筛选。没有成功样本时，指标对象为 null。目标值中的 Infinity 也属于样本，不能在展示层悄悄过滤；某些组合会使均值、中位数或标准差未定义，并通过 nullable 属性表达。准确规则以 [ExperimentStatistics 的 XML](../../src/Metaheuristics.Experiments/Results/ExperimentStatistics.cs)和 [ADR-0015](../decisions/0015-ordered-extended-evaluation-values.md) 为准，不能用零或 NaN 代替未定义结果。Experiment 级只汇总状态数量并记录调度至 Worker 结束的耗时，不把不同场景的目标值混成总体指标。

这些结果可以包含失败，`RunAsync` 返回并不表示全部运行成功。实验输入本身的错误，例如并发度无效或 seed 列表不足，仍直接报告给调用方；在执行阶段，工厂和 run 的非取消异常会转换为 Failed 记录。一个 run 失败后，已经完成的其他 run 保留；旧环境被丢弃，重建成功则继续该 Group 的剩余运行。若首次创建就失败，该 Group 的全部 repetition 失败；若重建失败，仅尚未执行的部分失败，其他 Group 继续。

因此，工厂是一条实际的失败隔离边界。对某个 Case 来说，相同的环境创建错误可能影响它的整个 Group，但不会把此前成功的运行改成失败。记录中的异常让调用方可以检查原因；Case 或 Experiment 的汇总状态说明整体完成情况，是否和何处有失败仍需查看状态计数与逐 run 记录。

取消与失败通过实验令牌区分。只有捕获到 `OperationCanceledException` 且实验令牌已经请求取消时，Runner 才按取消处理；自定义组件仅抛出该异常、而实验令牌未取消，仍被视为失败。实验取消后不再领取新 Group，已经完成的结果保留，正在执行的 run 若按上述条件因取消退出则标为 Canceled。创建或重建环境时捕获到符合上述条件的取消异常，会结束该 Group 并保留未开始 run 的 NotStarted 状态；若工厂抛出普通异常，即使实验令牌已取消，受影响的 run 仍记为 Failed。

取消仍是协作式的。Core 会在评估、Repair 和运行边界检查令牌，但不能强行终止正在执行的任意用户代码。输入有效且启动前已取消时，工厂不会被调用，整个结果保持 NotStarted。归纳 Case 或 Experiment 状态时，也先检查该层级是否有 Group 启动：没有则为 NotStarted；已经启动且仍有 Canceled 或 NotStarted run，则为 Canceled；其余情况下，有失败则为 Failed，否则为 Succeeded。这里的 Group 启动记录发生在 Worker 进入计划并通过入口取消检查后、调用工厂之前，不代表环境已经成功创建。这使尚未开始、执行失败和正常完成的样本可以分别计数，而不会用一个总状态擦掉部分结果。

当前结果不携带 `TConfiguration`、场景说明、算法参数或组件构造方式。需要把结果关联回配置时，调用方应保留原定义并通过 CaseId 关联。Experiments 也尚未提供内置文件保存、配置归档、归档读取、运行中结果流、进度回调或日志框架；Core 的轨迹是运行汇总数据，并非实时通知。这些边界对于后续扩展很重要：已有的内存结果和失败隔离可以作为设计依据，但不能把内部 Worker 或结果构造器当成现成的公共通知、持久化协议。

### 源码阅读入口

理解以上模型之后，可以沿配置、计划、执行和结果的顺序阅读源码。下面列出的内部方法只帮助定位当前实现；它们不是调用方需要依赖的接口，也不额外构成公共协议。参数、异常和成员级规则以源码 XML 及 [API Reference](../api/overview.md#运行重复实验) 为准。

| 阅读主题 | 源码入口 | 重点 |
| --- | --- | --- |
| 配置与工厂边界 | [ExperimentCase.cs](../../src/Metaheuristics.Experiments/Configuration/ExperimentCase.cs) | 强类型配置、非泛型调度入口、GroupContext 和 GroupSetup |
| 实验输入 | [ExperimentDefinition.cs](../../src/Metaheuristics.Experiments/Configuration/ExperimentDefinition.cs)、[ExperimentExecutionOptions.cs](../../src/Metaheuristics.Experiments/Configuration/ExperimentExecutionOptions.cs) | Case 集合与全局执行选项 |
| seed 与分组计划 | [ExperimentRunner.cs](../../src/Metaheuristics.Experiments/Execution/ExperimentRunner.cs)、[RunGroupPlan.cs](../../src/Metaheuristics.Experiments/Execution/RunGroupPlan.cs) | ResolveSeeds / CreatePlans 建立 seed 和 repetition 到 GroupIndex 的唯一映射 |
| 调度与环境重建 | ExperimentRunner；[ExperimentExecutionState.cs](../../src/Metaheuristics.Experiments/Execution/ExperimentExecutionState.cs) | Worker 领取 Group，ExecutePlan / CreateSetup 驱动环境；启动计数用于归纳状态 |
| 单次运行 | [OptimizationRunner.cs](../../src/Metaheuristics.Core/Execution/OptimizationRunner.cs)、[OptimizationContracts.cs](../../src/Metaheuristics.Core/Execution/OptimizationContracts.cs) | Context、Reset、Advance、停止与 Summary |
| 结果构造 | ExperimentRunner 内部 CaseResultBuilder；[BestPositionMatrix.cs](../../src/Metaheuristics.Experiments/Results/BestPositionMatrix.cs) | 按计划结果槽写入，复制位置，补齐未开始记录 |
| 返回值与统计 | [ExperimentResults.cs](../../src/Metaheuristics.Experiments/Results/ExperimentResults.cs)、[ExperimentStatistics.cs](../../src/Metaheuristics.Experiments/Results/ExperimentStatistics.cs) | 结果层级、执行状态和成功样本统计 |
| 回归证据 | [ExperimentRunnerTests.cs](../../tests/Metaheuristics.Tests/Experiments/ExperimentRunnerTests.cs) | 分组、并发、复用、失败重建、取消、位置、seed 和统计 |

接入自定义算法通常只需按 Core 接口实现 Optimizer，再在调用方工厂中创建它。若修改的是库本身的状态、并发、随机性或结果语义，则应按下一节进入完整 SDD，而不是从修改文件位于 Experiments 内部推断它只是局部实现。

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
