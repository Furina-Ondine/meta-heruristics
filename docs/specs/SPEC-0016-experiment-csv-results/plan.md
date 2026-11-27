# SPEC-0016 技术计划

## 元数据

- 状态：`Approved`
- 对应 Spec：[`spec.md`](./spec.md)
- Spec 基线提交：`bba7d0110fda0cc3fe5ef33bdfd1e0fb305cdc87`
- 覆盖需求：`FR-001`、`FR-002`、`FR-003`、`FR-004`、`FR-005`、`FR-006`、`FR-007`、`FR-008`、`FR-009`、`FR-010`、`FR-011`、`FR-012`、`NFR-001`
- 批准人：项目作者
- 批准日期：2026-11-27

## 当前实现调查

调查基线为 `f6f69b341934a7beb1fcc4dfbbd001d1363f1c98` 的运行时代码。

- [ExperimentCase](../../../src/Metaheuristics.Experiments/Configuration/ExperimentCase.cs) 保存强类型配置和 Group 工厂，没有输出条件 map。
- [ExperimentExecutionOptions](../../../src/Metaheuristics.Experiments/Configuration/ExperimentExecutionOptions.cs) 配置并发和 seed，没有文件输出选项。
- [ExperimentRunner](../../../src/Metaheuristics.Experiments/Execution/ExperimentRunner.cs) 创建 Group 计划及 Worker，使用 CaseResultBuilder 保留完整 run 与位置快照，返回 ExperimentResult。首次创建和异常重建、执行状态归纳需要结合目标生命周期重新安排。
- [结果层](../../../src/Metaheuristics.Experiments/Results/ExperimentResults.cs)及 [BestPositionMatrix](../../../src/Metaheuristics.Experiments/Results/BestPositionMatrix.cs) 为公开内存结果入口，没有本地 CSV 输出模块。
- [统计计算器](../../../src/Metaheuristics.Experiments/Results/ExperimentStatistics.cs) 从完整 run 集合提取成功样本；目标指标尚未限定为成功且可行。单样本标准差为零，耗时标准差为非 nullable TimeSpan。
- [现有测试](../../../tests/Metaheuristics.Tests/Experiments/ExperimentRunnerTests.cs)和[教程](../../../examples/Metaheuristics.ExperimentTutorial/Program.cs)消费返回结果。

## 必须实现的目标

需求层保持文件输出必选、RunAsync 返回 Task、当前 run 处理后释放完整数据、Case 只累计必要统计标量。输出准备在求解前完成，正常完成与协作取消均完成保存收尾。详细公共行为以 Spec 为准。

方案以硬件、操作系统和本地文件系统正常工作为前提。输出准备阶段处理可预见的配置、命名及条件列错误。

### 性能取舍

实验编排和输出优先采用容易理解、容易维护的实现。在公开行为与数值规则一致，且实现同样清楚时，选开销更低的写法。例如批次或 Case 能提前确定的信息准备一次，逐 run 直接使用。需要改变结构或增加专用路径的优化，以代表性端到端数据和 [工程规范](../../../ENGINEERING.md#性能) 为依据。

构造后固定的字段优先用 `readonly`，固定属性优先只提供读取入口。构造后共享且内容固定的集合优先使用不可变类型；拥有明确所有者、按连续下标访问的映射可用私有数组，准备阶段写入，执行阶段只读。一次构建、频繁按键查询的字典优先考虑 `FrozenDictionary`，选型时同时考虑构建成本。`readonly` 引用只固定引用本身，对象内容由其所有者管理。

可提前得知元素数量或可靠估计时，为 `List<T>` 等可增长容器在构造时设置初始容量，减少扩容和复制。根据预计实际数量分配；例如 Group 计划的数量由各 Case 的 `CaseMaxConcurrency` 求和得出，而统计样本数取决于实际成功或可行的 run，`Repetitions` 只是上限。

## 类型与所有权

一次 `ExperimentRunner.RunAsync` 持有只读 Group 计划、共享 seed 表、`CaseState[]`、Group 游标表和一个批次输出对象。Group 计划在批次内的顺序对应游标槽位，`CaseIndex` 则对应共享的 Case 状态。

| 类型 | 职责 |
| --- | --- |
| `ExperimentRunner` | 编排准备、调度、逐 run 提交及批次收尾。Group 执行为 `ExecuteGroupAsync` 方法，使用所属组的游标与独占的 `ExperimentGroupSetup` |
| `ExperimentGroupContext` | 每个 Group 一份只读计划，由 Runner 调度并直接传给同步工厂。工厂返回 `ExperimentGroupSetup` |
| `CaseState` | 每个 Case 一份，持有状态、统计样本和短锁。同一 Case 的 Group 共享这一实例 |
| `ExperimentStatisticsCalculator` | 在 Case 明细提交完成后，根据该 Case 的样本计算所选统计值 |
| `ExperimentCsvOutput` | 每个批次一份，负责 CSV 格式化并持有两张主表各自的 `StreamWriter` 和异步写入锁。轨迹文件在保存所属 run 时打开和关闭 |

## 批次文件与输出所有权

每次执行在配置的输出根目录下新建批次目录。批次内只有一份 `runs.csv` 和一份 `summary.csv`，分别承载所有 Case 的逐 run 明细和 Case 汇总；两表均携带批次和 Case 身份，明细另有 run 身份。批次拥有这两个共享 writer，并分别保证同一 writer 的完整记录串行写入。不同 Case 不另建主表。

Case 完成时立即计算并提交一次汇总，提交成功后释放该 Case 的统计样本，不等待其他 Case。汇总与 run 明细采用相同的提交和可见性规则：提交可以停留在标准缓冲，不要求立即可读，也不因 Case 完成而单独 Flush 或关闭共享 writer。正常完成或协作取消时，在所有 Group 退出、未开始记录补齐及各 Case 汇总提交结束后，统一排空并关闭两张主表。

按 [FR-005](./spec.md#fr-005可选逐-run-轨迹) 生成轨迹相对路径。准备时按 Case 输入顺序一次生成文件名片段，以 `CaseIndex` 索引。保留可用文字，用下划线替换路径分隔符及不可用的文件名字符。长度预算为 repetition 编号和冲突后缀留出空间。按规范化后的名称做不区分大小写的判重，冲突时按 Case 顺序分配未占用的编号后缀，文件名与 Group 完成顺序无关。

实际保存时复用所属 Case 的片段及当前 repetition index，首次保存时创建 `traces/`。每个轨迹 writer 由所属 run 独占，以新文件方式打开。按 FR-005 的列顺序直接格式化 Core 采集的轨迹点，写完并关闭后再向明细 writer 提交含 `trace_file` 的记录。

### 批次认领

批次准备时把已有的同名文件或目录视为占用，空目录也算占用。候选路径可用时先创建目录，再以 `FileMode.CreateNew` 打开 `runs.csv`。成功创建的一方持有该批次，沿用已打开的文件流写明细，并在启动 Group 工厂前以新文件方式创建 `summary.csv` 和写入表头。

多个 `RunAsync` 调用同时选中同一候选路径时，由 `runs.csv` 的独占创建决定归属。已占用的显式 `BatchId` 报告冲突，自动生成的标识尝试下一个序号后缀。其他文件操作异常沿用标准语义。

### 条件列与准备

按 Spec 的 FR-002、FR-003、FR-007 和 FR-008 一次确定两张主表的列名与顺序。条件名的排序和查找均使用 `StringComparer.Ordinal`。每个 Case 只保存自己提供的条件文本，预先完成文本化和 CSV 转义。写两张主表时，按批次列顺序从所属 Case 取值，缺少的字段直接留空。第一个 Group 工厂启动前完成列名检查、条件文本准备和两张主表的准备。

按 FR-003 检查两张主表的保留列名，包括本批次省略的可选列。名称使用 `StringComparer.Ordinal` 比较。实际表头只写本批次选中的统计列。

### 汇总列选择

同一批次的全部 Case 使用 `ExperimentOutputOption.SummaryMetrics`。其类型为 `[Flags]` 枚举 `ExperimentSummaryMetrics : ulong`。每个单列成员占一个独立位，下表从左到右依次分配位编号。

| 整组别名 | 位编号 | 单列成员 |
| --- | --- | --- |
| `Objective` | 0–5 | `ObjectiveSampleCount`, `ObjectiveMinimum`, `ObjectiveMaximum`, `ObjectiveMean`, `ObjectiveMedian`, `ObjectiveStandardDeviation` |
| `Iterations` | 6–11 | `IterationsSampleCount`, `IterationsMinimum`, `IterationsMaximum`, `IterationsMean`, `IterationsMedian`, `IterationsStandardDeviation` |
| `Evaluations` | 12–17 | `EvaluationsSampleCount`, `EvaluationsMinimum`, `EvaluationsMaximum`, `EvaluationsMean`, `EvaluationsMedian`, `EvaluationsStandardDeviation` |
| `Duration` | 18–23 | `DurationSampleCount`, `DurationMinimum`, `DurationMaximum`, `DurationMean`, `DurationMedian`, `DurationStandardDeviation` |

每个整组别名由对应六个单列成员按位或组成。`None` 为零，只输出固定信息与条件列；`Default` 为 `Objective | Duration`，是 `SummaryMetrics` 的默认值；`All` 为四个整组别名的并集。`Default | EvaluationsMean` 在默认列之外加上评价次数均值。准备输出时拒绝 `All` 之外的位，并据此确定整批表头。

Case 只为所选数值统计需要的指标保存样本。仅选择样本数时直接使用 Case 的成功或成功且可行计数。计算所选统计量时可以计算必要的中间量，例如标准差所需的均值；输出只写所选列。`runs.csv` 仍保存可取得的原始值。

## 缓冲机制与写入策略

### 标准文本输出

直接使用 `StreamWriter` 处理有限字符缓冲与 UTF-8 编码，底层 `FileStream` 处理字节缓冲与文件 I/O。实验输出只保留当前正在处理的数据、标准缓冲和 Case 统计所需标量。保留标准缓冲容量作为起点，避免逐 run 打开、刷新或关闭明细文件。

批次复用两张主表的 writer，轨迹按逐 run 文件生命周期创建与关闭。主表底层文件以 `FileAccess.Write` 和 `FileShare.Read` 打开，允许使用兼容共享方式的读取者访问。关闭 AutoFlush，正常完成与协作取消按批次排空并关闭。文本使用 UTF-8 无 BOM，记录以 LF 结束。

各 Group 在写入锁外将当前 run 格式化为一条完整的 CSV 记录，复用准备阶段生成的固定文本。字段文本按 FR-002 格式化，耗时用毫秒 `F3`。取得相应 writer 的锁后，通过一次 `WriteLineAsync` 提交整条记录。使用 `StringBuilder` 组装时可直接提交该 Group 独占的 builder，等待写入完成后再复用。

### 同步计算与异步 I/O

- CPU 求解继续同步执行，由有界 Worker 承担；Worker 的编排路径允许 await 文件操作。
- 底层 FileStream 以 FileOptions.Asynchronous 打开，StreamWriter 使用 WriteAsync/WriteLineAsync；正常收尾通过 DisposeAsync 排空并关闭，不逐条刷新。
- 每个 Group 依次完成“求解当前 run → 格式化必要数据 → await 保存 → 下一 run”。借用位置在下一次 Reset 前使用完；当前 run 保存期间允许持有必要数据，不累计已完成 run。
- 异步等待用于避免调用线程同步阻塞，不要求计算和保存形成流水线。不会为每条记录额外 Task.Run，也不采用未等待的后台写入。
- 同一 StreamWriter 的完整记录使用可异步等待的互斥串行提交。格式化在互斥范围之外完成，提交结束后释放 writer 的互斥，再进入 Case 统计更新。
- 将文件操作放在求解及 Group 工厂的失败处理之外，由文件 API 和执行任务按标准语义传播异常。writer 由各自的所有者通过 `await using` 释放。
- 用户协作取消停止计算与投放，必要保存及关闭不使用已取消的计算令牌，避免中断既定收尾。

WriteAsync 完成可能只表示字符已进入标准缓冲；缓冲容纳当前记录时可以同步完成，不保证产生底层 I/O 或线程切换。它不等于逐条 Flush，也不承诺更快或持久化到设备。实际等待发生时，该 Group 仍需等待保存，其他 Worker 可继续执行。

上述行为依据 [StreamWriter 文档](https://learn.microsoft.com/en-us/dotnet/api/system.io.streamwriter?view=net-10.0)、[.NET 10.0.11 实现](https://github.com/dotnet/runtime/blob/v10.0.11/src/libraries/System.Private.CoreLib/src/System/IO/StreamWriter.cs)与 [FileOptions.Asynchronous](https://learn.microsoft.com/en-us/dotnet/api/system.io.fileoptions?view=net-10.0)；标准库行为与本项目的调度选择分别论证。

### Group 调度与任务生命周期

使用 `Parallel.ForEachAsync` 执行既定 Group 计划，显式将 `MaxDegreeOfParallelism` 设为 `GlobalMaxConcurrency`，将 `TaskScheduler` 设为 `TaskScheduler.Default`。每个循环体执行一个完整 Group。Group 同步求解，等待当前 run 的异步输出完成，再进入下一 run。标准调度器负责限制并发、领取计划和等待全部 Group 退出，Runner 负责实验状态和文件收尾。

GlobalMaxConcurrency 约束尚未结束的 Group 数，包括正在等待输出的 Group，不表示固定线程数或始终满载的 CPU 核数。await 前后仍由同一个 Group 独占 setup，但允许换线程继续执行。seed、Group 映射和 run 身份由既定计划确定，不依赖线程或完成顺序。

`Parallel.ForEachAsync` 的外部取消令牌保持默认。Group 计划以惰性枚举交给循环，调用方请求取消时结束枚举。在用的 Group 将调用方令牌与循环体令牌链接，用于在进入工厂和每次求解前检查，以及传给 `OptimizationRunner.Execute`。工厂通过 `ExperimentGroupContext` 读取原始调用方令牌。其他 Group 发生故障时，在途同步工厂返回后，Runner 在进入求解前观察到循环取消。

调用方取消由 Group 协作处理。未处理的保存异常经循环任务传播，并通过循环体令牌停止后续工作。循环成功返回后，Runner 才在调用方已请求取消时执行补齐。循环和关闭文件均使用标准任务异常行为。此安排避免 [`Parallel.ForEachAsync` 的外部取消行为](https://source.dot.net/System.Threading.Tasks.Parallel/System/Threading/Tasks/Parallel.ForEachAsync.cs.html#625) 将循环体故障报告为取消。

作为结构比较，保留显式 Worker 时，Task.Run(() => RunWorkerAsync(...), CancellationToken.None) 也是正确方案；Func<Task> 重载会跟踪完整异步任务，RunWorkerAsync 与 ExecutePlanAsync 逐层 await 保存。Task.WhenAll 负责等待全部退出，但故障后的协作取消仍需 Runner 自行发起。不得只删除 Task.Run 后直接依次启动 async Worker：同步求解以及可同步完成的缓冲写入会在调用线程持续执行，妨碍其他 Worker 及时启动。

任务语义见 [Task.Run](https://learn.microsoft.com/en-us/dotnet/api/system.threading.tasks.task.run?view=net-10.0)、[async 方法同步执行部分](https://learn.microsoft.com/en-us/dotnet/standard/asynchronous-programming-patterns/common-async-bugs#async-method-runs-synchronously)及 [Parallel.ForEachAsync](https://learn.microsoft.com/en-us/dotnet/api/system.threading.tasks.parallel.foreachasync?view=net-10.0)。必要验证覆盖缓冲写入同步完成、强制异步等待、Group 并发上限、Case 汇总提交后无该 Case 的后续明细，以及共享主表关闭前等待全部 body 退出并完成正常取消的补齐与汇总。

### 保存完成与恢复

`WriteLineAsync` 完成表示该记录已提交给 writer。正常完成和协作取消通过关闭 writer 排出进程内缓冲，由操作系统负责后续写入设备。

含逗号、双引号、CR 或 LF 的 CSV 字段用双引号包住，字段内双引号写成两个双引号。表头使用相同规则，位置字段按 FR-004 编码为 JSON 后再做 CSV 转义。运行中读取及进程中断后读取共用同一规则：取到最后一个引号外的 LF，再解码并解析完整记录。Windows 上读取者以只读权限打开，并允许已有的写句柄继续打开，例如 .NET 读流使用 `FileAccess.Read` 和 `FileShare.ReadWrite`。

两张主表分别缓冲，在运行期间读取时，两张表的记录可见进度可能不同。

## Case 数据收集与统计

### 持有数据

每个 Case 使用一个内部可变状态对象，维护所需统计样本、状态计数、启动事实、维度及实际并发度，不拥有批次共享 writer。下文以 CaseState 表示这一职责。Core 继续拥有当前 run 的 Summary、Trace 与借用位置；Case 状态只从中提取下列标量，不接收完整结果对象作为长期存储。

| 数据 | 收集条件 | 表示与用途 |
| --- | --- | --- |
| 目标值样本 | 所选统计需要，且 run 成功、最终解可行 | 可选的 List<double>，计算目标值的精确统计 |
| 迭代数样本 | 所选统计需要，且 run 成功 | 可选的 List<double>，与现有统计入口采用相同的 int 转换 |
| 评价次数样本 | 所选统计需要，且 run 成功 | 可选的 List<double>，与现有统计入口采用相同的 long 转换；默认不分配和收集 |
| 耗时样本 | 所选统计需要，且 run 成功 | 可选的 List<double>，保存按现有统计入口转换的 Duration.Ticks，不提前换算或舍入到毫秒 |
| 成功数量、成功且可行数量 | 对应成功明细提交完成 | 两个整数计数，独立于是否启用数值指标累计 |
| 失败、取消、未开始数量 | 对应状态的明细提交完成 | 三个整数计数，不为这些状态保存数值样本或异常对象 |
| 是否开始过 Group | 进入首次 Group 工厂前 | 一个布尔值，用于区分完全未启动和启动后的取消；批次不另设一套启动计数 |

成功数量、成功且可行数量及其他状态计数在明细提交成功后累计。成功但不可行数量为成功数量与成功且可行数量之差，可行率以成功数量为分母。目标值样本数从成功且可行数量取得，其他指标样本数从成功数量取得。Case 状态、可行计数、可行率及完成判定独立于所选统计列。

所需样本的 List<double> 是统计计算输入；评价次数和 ticks 的 long 转 double 沿用既有统计精度，转换时机从汇总提前到采集。逐 run 明细直接使用 Summary 中的原始 long 和 TimeSpan。样本存储随实际采集的有效样本数增长，精确中位数所需数据保留到本 Case 汇总完成。

Case 的维度一致性由同一状态中的已知维度负责。每个 Group 另有一个独占的处理游标，表示下一个尚未提交明细的 repetition；稳定身份、Group 映射和 seed 来自既定计划，不复制进统计样本。首次创建和异常重建共用创建流程，运行异常后不复用旧 Optimizer。

按 FR-011 从启动事实和状态计数统一归纳 Case 状态，写入 `summary.csv` 的固定状态列。移除 `ExperimentExecutionState` 及重复的状态判断。

### Case 实际并发度

`peak_concurrent_runs` 记录同一 Case 内重叠的同步求解调用数量的峰值。Case 状态维护当前处于同步求解调用区间的数量及其峰值：进入 `OptimizationRunner.Execute` 调用时计入，成功返回、异常或取消退出时均在 finally 路径退出计数。工厂创建、格式化、轨迹保存及等待共享 writer 不计入；从未进入求解的 Case 记录为零。具体同步实现留到编码时确定。

该值来自实际调用重叠。`CaseMaxConcurrency` 确定每个 Case 的分组数量，`GlobalMaxConcurrency` 限制批次内尚未结束的 Group 数。

### Group 与 Case 状态的关联

每次 `RunAsync` 根据本次 Cases 的固定顺序创建 `CaseState` 数组。`CreatePlans` 使用同一顺序填写各 Group Context 的内部 `CaseIndex`。Case 状态属于本次实验执行。

调度每个 Group 时，通过 `caseStates[group.CaseIndex]` 取得对应状态，并将该引用传给 Group 执行方法。Group 内所有顺序 run 复用同一引用。同一 Case 的多个 Group 绑定同一个实例。

`CreatePlans` 按 `CaseMaxConcurrency` 确定每个 Case 的 Group 数，保持现有均衡分组和计划顺序。每个 Group 在计划阶段创建一个 `ExperimentGroupContext`，持有所属 Case 的身份、组号、repetition 区间及共享 seed 快照。Group 用 `FirstRepetition + nextOffset` 得到当前 repetition，并按该下标取 seed。移除 `RunGroupPlan`、逐 Group 的 repetition 与 seed 数组，以及 Case 的 repetition 到 Group 反查数组。

每个 Group 独占的 `nextOffset` 在提交明细后推进。Runner 等到所有 Group 退出后，按原区间与游标补齐取消尾部，并通过 `CaseIndex` 取得原 `CaseState`。首次创建与失败后重建 setup 都向工厂传入同一个 `ExperimentGroupContext`。

### 当前 run 的提交

1. 在当前 Group 内读取 Summary、借用位置及轨迹，完成当前 run 的格式化与独立轨迹文件保存；此时尚不启动下一次 Reset。
2. 按批次明细 writer 的串行写入约束，await 完整 run 明细写入共享 StreamWriter。这里的提交允许停留在标准缓冲，不要求逐条 Flush。
3. 明细提交成功后，在该 Case 的短锁内更新状态计数和所需样本，并判断已提交数量是否首次达到 Case.Repetitions。成功且可行的 run 计入可行成功计数，成功 run 按所选列和样本口径追加标量。Group 独占的处理游标在提交成功后推进。
4. 使已提交数量达到 Case.Repetitions 的提交者负责汇总。在 Case 锁外计算所选统计值，再按汇总 writer 的串行写入约束提交一条记录并释放统计样本。

每个 Case 拥有独立的统计短锁。锁只覆盖计数、样本追加和完成判定，与 writer 的异步互斥分开取得和释放。一次计算结果在当前提交期间可以存在，完成后不进入 Case 或 Group 的长期结果集合。

### 汇总与释放

已提交数量从独立累计的成功、失败、取消及未开始数量求和。该数量首次达到计划总数时计算所选统计值，并将一条汇总提交到批次 `summary.csv`。汇总提交成功后释放已分配的样本列表。`None` 按同一规则提交一次汇总。独立轨迹文件在对应 run 明细提交前已保存并关闭。

统计计算器对每项需要样本的指标原地排序一次，复用排序结果计算所选统计值及必需中间量。只选极值时也从排序结果的两端取值。保留现有 Infinity 分类、缩放及补偿求和、排序后的遍历次序和抗中间溢出中位数计算。短生命周期的内部统计值用于格式化本次汇总。

CSV 只格式化已算出的统计值。空样本、可空标准差和耗时转换由统计计算器按 [SPEC-0017 Plan](../SPEC-0017-single-sample-standard-deviation/plan.md) 处理。

### 协作取消与 Group 恢复

求解因调用方取消抛出 `OperationCanceledException` 时，提交当前 run 的 `Canceled` 记录后退出 Group。仅循环体令牌因其他 Group 的故障而取消时，观察到该取消的尚未完成求解直接退出。协作取消时，待循环成功返回后按各 Group 的游标将未处理尾部写为 `NotStarted`。未被调度的 Group 游标仍为零，启动前已经取消也沿用同一路径。

补齐仍使用同一 Case 提交入口，因此最终记录自然触发汇总和释放，无需为未启动的 Group 模拟开始或结束通知。运行期间游标由所属 Group 独占更新，全部 body 退出后由补齐路径接管，不需要每个 run 的状态数组或完成位图。

正常完成和协作取消均在所有明细及 Case 汇总提交结束后，统一排空并关闭批次共享 writer；Case 完成不结束这些 writer 的生命周期。

工厂因协作取消退出时，尚未开始的 run 由补齐路径记为 `NotStarted`。首次创建的非取消失败将该 Group 的全部 run 记为 `Failed`，重建的非取消失败只标记剩余 run。

## 公共 API 与配置

```csharp
public static Task RunAsync(
    ExperimentDefinition experiment,
    ExperimentExecutionOptions options,
    CancellationToken cancellationToken = default);
```

调用方通过 `new ExperimentExecutionOptions(output)` 提供必需的输出设置。`Output` 为只读属性，并发上限和 seed 继续通过现有属性配置。`ExperimentOutputOption(ExperimentOutputType outputType, string outputTarget)` 提供只读的 `OutputType` 和 `OutputTarget`。初版格式为 `Csv`，输出目标是本地根目录，每次执行在该目录下新建批次目录。校验输出类型、目标和条件后再调用 Group 工厂；目录和文件准备错误向调用方传播。

输出选项通过可选的 `BatchId` 指定批次标识。用同一个值作为输出根目录下的直接子目录名及两张主表的 `batch_id`。显式值按直接子目录名校验，已存在则在启动 Group 工厂前报告冲突。省略时用 `batch-yyMMdd-HHmmss` 生成标识，重名时依次附加 `-01`、`-02` 等序号。

`SavePosition` 和 `SaveTrace` 是输出选项的 `init` 属性，默认均为 `true`。现有 `TraceOptions` 决定是否采集轨迹，`SaveTrace` 决定是否将已采集的轨迹写入文件。

`SummaryMetrics` 是输出选项的 `init` 属性，接受上述单列成员及整组别名的组合。

`ExperimentCase.RunGroupCount` 改名为只读属性 `CaseMaxConcurrency`，基类和泛型 Case 的构造参数统一改名为 `caseMaxConcurrency`。泛型 Case 构造器默认值为 `1`。越界时抛出 `ArgumentOutOfRangeException`，参数名为 `caseMaxConcurrency`。迁移引用旧属性和使用旧命名参数的调用点。

`ExperimentCase<TConfiguration>` 构造器在 `caseMaxConcurrency` 后增加可选的 `IReadOnlyDictionary<string, object?>? conditions = null`。调用方从实际使用的配置提取条件。Case 构造时复制键值关联；准备阶段按本批次条件列并集生成表头，明细和汇总共用该 Case 的条件文本。

按 FR-003 使用条件键的原名，例如 `batAlpha` 和 `cuckooAlpha`。条件准备时对非空值调用默认 `ToString()`，空值写入空字段。预先格式化的复合信息按普通条件文本转义。

`ExperimentGroupContext` 用 `int FirstRepetition` 和 `int RepetitionCount` 替代 `RepetitionIndices`，`Seeds` 的类型改为 `ReadOnlySpan<ulong>`。同步工厂读取从批次 seed 快照切出的区间，`Seeds[i]` 对应 `FirstRepetition + i`。Context 持有底层数组和区间，访问属性时生成 span。`CaseIndex` 仅供 Runner 内部使用。

以下调用使用[实验教程](../../../examples/Metaheuristics.ExperimentTutorial/Program.cs)中的 `CaseConfiguration` 和 `CreateGroup`：

```csharp
var configuration = new CaseConfiguration(
    AlgorithmKind.Pso,
    ProblemKind.Sphere,
    Dimension: 2,
    PopulationSize: 20,
    MaxIterations: 10,
    LowerBound: -5,
    UpperBound: 5);

var experimentCase = new ExperimentCase<CaseConfiguration>(
    id: "pso-sphere",
    configuration: configuration,
    repetitions: 30,
    createGroup: static (config, _) => CreateGroup(config),
    caseMaxConcurrency: 2,
    conditions: new Dictionary<string, object?>
    {
        ["population_size"] = configuration.PopulationSize,
        ["max_iterations"] = configuration.MaxIterations,
    });

var options = new ExperimentExecutionOptions(
    new ExperimentOutputOption(ExperimentOutputType.Csv, "results")
    {
        BatchId = "pso-grid-01",
        SummaryMetrics = ExperimentSummaryMetrics.Default | ExperimentSummaryMetrics.EvaluationsMean,
        SaveTrace = false,
    })
{
    GlobalMaxConcurrency = 2,
    BaseSeed = 10001,
};

await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), options);
```

示例执行正常完成或协作取消后，可从 `results/pso-grid-01` 读取批次产物。逐 run 状态在 `runs.csv`，Case 状态和统计在 `summary.csv`。

移除 `ExperimentResult`、`ExperimentCaseResult`、`ExperimentRunResult`、`BestPositionMatrix` 及整批 run 集合。统计值和状态归纳仅用于内部汇总，相关结果类型按使用情况内收或删除。Experiments 继续只引用 Core，并由强类型工厂提供执行组件；位置和轨迹在 Reset 或重建前完成读取和提交。

按 [工程规范的发布规则](../../../ENGINEERING.md#版本发布) 记录文件消费、执行入口、结果类型移除、并发配置改名及 Group 工厂上下文的迁移方式。

## 方案选择所需证据

端到端性能验证覆盖参数网格中的大量短 run（例如上千 Case、每 Case 约十次）和一组典型长 run。使用仓库内实际算法和固定 seed、预算及并发设置，记录包含文件关闭的批次总耗时、分配量及最终排空耗时。首版以实测报告验收，不设置统一的性能硬门槛。

先评价简单标准库方案能否满足正确性、生命周期和错误边界。没有具体缺口时，不以增加自制缓冲或测量框架作为起点。

若需要成本比较：

- 基线必须包含直接使用标准缓冲、且不逐 run Flush 的路径。
- 同一编码、序列化、输出内容、同步方式及刷新策略下比较容量或缓冲实现；逐 run Flush 只能作为刷新策略的单独对照。
- 分清格式化分配、额外复制、写入调用、最终排空和完整实验墙钟；不能将“少 Flush”的收益归因于某个自制类。
- 代表性端到端证据使用实际算法与可比 seed/预算；合成负载仅用于隔离局部问题。
- 仅保留支持具体结论的必要数据、环境、源码身份和复现命令。验收结果在 Verification 集中记录，不用多个 passed 摘要替代原始观测或可运行验证。

## 需求—澄清与验证映射

| 需求 | 技术决策与验收范围 |
| --- | --- |
| FR-001 | 验证已有空目录视为占用。两个执行争用同一候选名时，显式 ID 只有一个执行启动 Group，自动 ID 各自得到不同的目录。两张主表的 `batch_id` 与批次目录名一致，多 Case 共用主表且记录不交错 |
| FR-002 | 多 Case 明细共存时保持稳定身份及完整记录。核对四类状态、停止原因、布尔值、无穷与缺失值的 CSV 文本。评价次数汇总关闭时，`runs.csv` 仍保存原始 `evaluations` |
| FR-003 | 两张主表末尾追加相同顺序的条件键并集，调换 Case 顺序不改变条件列顺序。缺失条件留空。覆盖 CSV 转义、工厂前文本化和列名冲突检查，包括被省略的可选列名 |
| FR-004 | 借用位置在 Reset 前读取。核对保存开关、空字段和 JSON 数组中有限值及三种非有限值的往返读取 |
| FR-005 | 验证采集与保存组合、可直接使用的 Case ID、文件名字符替换及大小写冲突。未保存轨迹时路径留空。核对固定表头和采样点，文件关闭后通过 `trace_file` 定位所属 run 的轨迹 |
| FR-006 | 在运行中打开主表，覆盖两表不同可见进度、超过缓冲容量的记录及关闭排空。运行中和强制终止后均按完整记录读取，覆盖引号内换行和截断的末条 |
| FR-007 | 一个 Case 完成时即提交且仅提交一次汇总并释放标量，其他 Case 可继续运行；汇总与 run 采用相同缓冲可见性，不触发逐 Case Flush 或提前关闭共享主表；验证启动前取消与工厂中取消的 Case 状态区别 |
| FR-008 | 核对默认、单列、整组和空选择的表头；验证整组别名等于六列并集、只选样本数时直接使用计数、只选标准差时保留数值规则及隐藏中间量 |
| FR-009 | 外部标准工具读取与 30+70 原始样本合并 |
| FR-010 | 核对 Task 入口、完整结果删除与对象持有范围。用可控的循环体故障核对异常传播和取消收尾的分界 |
| FR-011 | 核对 `CaseMaxConcurrency` 的默认值和 `1..Repetitions` 边界。核对工厂首次创建与重建所见的 repetition 区间、seed 切片和调用方令牌。用五次分两组验证映射为 `[0,0,0,1,1]`，验证取消补齐使用同一区间。核对 Case 内实际求解重叠峰值，成功/异常/取消均退出计数，工厂或保存等待不计入，从未求解为零 |
| FR-012 | 验证无效输出设置、显式批次标识冲突及条件名冲突均在调用 Group 工厂前报告 |
| NFR-001 | 用 Python/R 核对代表性 CSV/JSON；以固定 seed 和迭代或评价预算对照 Core 单次执行或独立参考结果；分别记录单次运行计时及含保存的实验墙钟 |

实现后完成普通正确性审查，再单独审查过度防御、结构简洁和可读性。最终 Verification 核对代码、测试、XML、示例、指南、架构概览和相关 ADR。

## 文档与决策影响

| 入口 | 选定方案后的处理 |
| --- | --- |
| [架构概览](../../architecture/overview.md) | 核对重复实验数据流、文件/标量所有权、收尾、错误和限制；实现前维持当前内存结果现状 |
| [用户手册](../../guides/user-guide.md)及[教程](../../../examples/Metaheuristics.ExperimentTutorial/Program.cs) | 实现后改用必需输出与文件消费，明确缺失、统计、取消和保存行为 |
| [API Overview](../../api/overview.md)及源码 XML | 随选定公共签名更新入口、异常与生命周期契约 |
| [开发者手册](../../architecture/developer-guide.md) | 按实际组件更新职责、状态、源码地图和扩展边界 |
| [README](../../../README.md) | 核对能力摘要与导航 |
| [ENGINEERING](../../../ENGINEERING.md) | 同步批量实验并发配置名。核对依赖、工厂、隔离、随机性及数值规则 |
| Spec/ADR 索引 | 区分已批准目标与实现状态；[ADR-0028](../../decisions/0028-file-owned-experiment-results.md)解释文件所有权，不预定自制缓冲组件 |

## 待决事项

内部类型名、实际并发计数的同步实现、成员签名及测试访问方式在后续设计与编码时确定。
