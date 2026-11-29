# SPEC-0018 技术计划

## 元数据

- 状态：`Approved`
- 对应 Spec：[生产库性能基准](./spec.md)
- Spec 基线提交：`5111a1acc37c3f943a4023bbbd8556f399be9209`
- 覆盖需求：`FR-001`、`FR-002`、`FR-003`、`FR-004`
- 批准人：项目作者
- 批准日期：2026-11-28

## 重整前的状态与实施方案

本节记录首版重整前的状态和当时的实施选择。当前用例与使用方式见[运行指南](../../benchmarks/README.md)。

重整前，`Metaheuristics.Benchmarks` 是 solution 内的 .NET 10 可执行项目，直接引用 Core 与 Algorithms，使用仓库固定的 BenchmarkDotNet 0.15.8。`Program` 已将普通命令参数交给 `BenchmarkSwitcher`。原有的随机、Repair 和四个真实 Optimizer 用例可作为实现起点。Firefly、PSO、随机源比较与 RunGroup 调度文件混有候选、旧副本和模拟路径。当时尚无直接调用 `ExperimentRunner.RunAsync` 的基准，SPEC-0016 的实测批次可作为负载参考。

| 方案 | 判断 |
| --- | --- |
| 在现有项目内重整三层 | 采用。复用基准入口、构建和报告工具，新增一个到 Experiments 的直接项目引用。 |
| 为 Experiments 或峰值另建项目 | 放弃。三层共享同一个开发者入口，隔离测量用独立进程即可。 |
| 维护自有通用运行器与外部用例格式 | 放弃。现有 BenchmarkDotNet 已支持参数、筛选和报告。用类型化的项目内 fixture 维护首版用例即可。 |

在现有项目按 `Core`、`Algorithms`、`Experiments` 命名空间与同名 BenchmarkDotNet 分类组织。基准类负责调用与计量边界，类型化用例定义负责参数及可复用数据。Algorithms 与 Experiments 共用 Sphere 和随机初始化实现。Experiments 的短批次定义由时间、分配及峰值入口共用，峰值只改变重复数。仅由 Benchmarks 组装三层生产入口，沿用当前运行时公开契约。

## 首版工作负载

Core 的批量采样和 Repair 输入长度与 Algorithms 的问题维度统一采用 `10`、`30`、`50`、`100`、`160`、`320`。

### Core

| 用例 | 固定配置 | 数量 |
| --- | --- | ---: |
| 标量随机采样 | `NextULong`、`NextDouble()`、`NextDouble(-5, 5)`、`StandardNormal.Sample`，每次操作为一个样本 | 4 |
| 批量随机采样 | `Fill(Span<ulong>)`、单位及 `[-5, 5)` 的 `Fill(Span<double>)`、`StandardNormal.Fill`，各用六档输入长度。每次操作为一次完整 Fill | 24 |
| Repair | Clamp、Reflect、RandomReset，标量边界 `[-5, 5]`，各用六档输入长度。每块按从零开始的索引构造输入，索引模 8 为 0 时取 `-7`，为 4 时取 `7`，其余取 `1` | 18 |
| 评价比较 | `EvaluationComparer.IsBetter`，最小化，双方可行 `1` 对 `2`，以及可行目标 `2` 对不可行目标 `1` 的双向比较。不可行方总违背量和最大违背量均为 `1`，一个约束违背 | 3 |

随机源和普通缓冲在 `GlobalSetup` 准备。单值和 Fill 分开定义参数，只有 Fill 展开长度。常设采样使用现有固定 seed，普通采样为 `0x0123456789ABCDEF`，正态为 `0x0BADF00DCAFEBEEF`。计时测稳态流，真实调用推进随机状态。单值基准返回采样值，批量基准只读取末项供 BenchmarkDotNet 消费。校验用固定调用次数与相同 seed 复跑，记录实际向量宽度及整块和尾部覆盖。

按各操作的实际块宽核对六档长度的整块和尾部覆盖。Repair 每个基准调用测 `1024` 个独立输入块，按每次 Repair 报告。预分配输入，在 `IterationSetup` 恢复模板和以普通采样 seed 创建的随机状态。固定一次基准调用每迭代，逐块各修复一次，设置 `OperationsPerInvoke = 1024`。运行 Repair 用例时核对选定长度的模板越界项数与修复结果，按该长度的实际越界项数核对 RandomReset 消耗的样本。评价比较预先构造输入，直接返回比较结果。

### Algorithms

独立定义算法集与问题集。算法集为 Bat、Cuckoo、PSO、Firefly。问题集如下，三个问题均最小化。

| 问题 | 目标与约束 | 初始化范围 / Clamp 边界 |
| --- | --- | --- |
| Sphere | `sum(x[i]²)` | `[-10, 10)` / `[-5, 5]` |
| 带约束的 Sphere | Sphere 目标，约束违背量为 `max(0, -x[0])` | `[-10, 10)` / `[-5, 5]` |
| Rastrigin | `10 × D + sum(x[i]² - 10 × cos(2π × x[i]))` | `[-5.12, 5.12)` / `[-5.12, 5.12]` |

每个算法与问题组合均使用上述六档维度、种群 `64`、`MaxIterations(30)`、seed `20260905` 和 `20261128`，关闭轨迹。每个组合分别测首次创建和顺序复用工作区，合计 `4 × 3 × 6 × 2 × 2 = 288` 个用例。Cuckoo 固定 `LevyCandidateCount = 2` 和 `AbandonmentRate = 0.25`，其余算法参数使用生产默认值并记录实际配置。版本比较使用相同用例与配置。

算法注册明确提供类型和构造工厂。用例发现时从生产算法程序集枚举公开、具体的 `IOptimizer` 实现，比较其类型集合与注册集合，并核对参数展开覆盖完整的算法–问题组合和上述配置。新增算法遗漏注册时报告类型。工厂仍负责实际构造，程序集枚举仅用于计量外的完整性检查。

`OptimizationRunBenchmarks` 的两个被测方法均直接返回真实 `OptimizationRunSummary`。首次创建在计量窗口内构造优化器并调用 `OptimizationRunner.Execute`。顺序复用在 `GlobalSetup` 用 `ulong.MaxValue` 对同维实例执行一次，后续每次计量仍覆盖重新初始化、迭代和取得汇总。Problem、Initializer 和 Options 在测量前组装。以被测方法外层的耗时为准，Runner 内部的 `Elapsed` 从 Context 构造后才开始。

运行所选算法用例时，在计量外走同一执行路径并核对实际迭代数及评价数。Bat、PSO、Firefly 的预期评价数为 `64 × (30 + 1) = 1984`，Cuckoo 为 `64 + 18 × 30 = 604`。带约束的用例另用 `MaxIterations(0)` 检查初代确实包含可行与不可行个体。计量路径直接使用纯约束函数。涉及数据依赖的移动或 Repair 次数变化时，在计量外核对额外工作量。

### Experiments

| 用例 ID | Case、单次 run 和重复数 | Case / 全局并发上限 | BaseSeed | 指标 |
| --- | --- | --- | ---: | --- |
| `ShortGrid10` | 维度 `2–11` × 种群 `16–52` 步长 `4` × 迭代上限 `4–13`。`1000` Case 各 `10` 次，共 `10000` runs | `1 / 8` | `220001` | 时间、分配、峰值 |
| `LongPso30` | 维度 `30`、种群 `50`、迭代上限 `500`。`1` Case × `30` runs | `4 / 8` | `330001` | 时间、分配 |
| `MixedPso` | 维度 `30`、种群 `50`，两个 Case 各重复 `4` 次。短 Case `10` 迭代，长 Case `500` 迭代，共 `8` runs | `2 / 2` | `440001` | 时间、分配 |
| `ShortGrid100` | `ShortGrid10` 的同一 Case 网格，各重复 `100` 次，共 `100000` runs | `1 / 8` | `220001` | 峰值 |

均用真实 PSO 解同一 Sphere，初始化为 `[-5, 5)`，Clamp 边界为 `[-5, 5]`。关闭轨迹采集及保存。CSV 启用 `SavePosition` 和默认的目标值、耗时统计。Case ID 由维度、种群及预算确定，与重复数无关。Runner 以 `BaseSeed + repetitionIndex` 派生 seed，两个短网格批次共用序列前缀。`ShortGrid10` 和 `LongPso30` 沿用 [SPEC-0016 的负载配置](../SPEC-0016-experiment-csv-results/verification.md#代表性批次成本)。

`MixedPso` 按短 Case、长 Case 的顺序定义，Runner 按短 Group 0、长 Group 0、短 Group 1、长 Group 1 的顺序供给同一个调度器。两类 run 的评价数分别为 `550`、`25050`。运行该用例时核对计划供给及 CSV 中的 Case、Group、重复序号与实际工作量。每个 Case 的两个 Group 分别覆盖索引 `0–1`、`2–3`，结果按业务键读取。

`ExperimentBatchBenchmarks.RunBatch` 每个基准调用完整等待一次 `ExperimentRunner.RunAsync`，覆盖计划、求解、统计和 writer 关闭。每迭代一次调用。计量前准备 Experiment 定义、Options 和独占临时根目录，指定固定批次名 `batch`；批次子目录和文件由 Runner 创建。计量后解析实际 CSV，校验成功后清理本次进程创建的临时根。计量以整个 API 调用到完成为准。

批次校验按列名解析 `runs.csv` 和 `summary.csv`。核对批次 ID、Case 数和 `(case_id, repetition_index)` 的唯一性与覆盖，校验 seed、`Succeeded` 状态、迭代上限及 PSO 评价数 `population × (iterations + 1)`。校验 `summary.csv` 每 Case 的计划数和成功数等于重复数，失败、取消和未启动数为零。检查位置列和轨迹配置。异步结果正常返回但 CSV 中存在失败时，该样本判失败。CSV 解析、验证与清理置于计量外，峰值与普通批次共用这套校验。

## 运行入口与测量口径

- **时间与分配**。采用 BenchmarkDotNet 独立 worker。时间运行使用原生命令，分配另行加 `--memory`，基准类移除默认启用的 `[MemoryDiagnoser]`。时间证据取自独立时间运行，分配证据取自诊断运行的 `Allocated`，按一次调用、run 或完整批次报告。在 .NET 10 上，BenchmarkDotNet 0.15.8 统计 worker 进程中的托管分配，包括批次异步任务。该统计窗口不包含迭代准备与清理。 [官方命令参数](https://benchmarkdotnet.org/articles/guides/console-args.html) · [分配窗口源码](https://github.com/dotnet/BenchmarkDotNet/blob/v0.15.8/src/BenchmarkDotNet/Engines/Engine.cs#L198-L244) · [分配计数源码](https://github.com/dotnet/BenchmarkDotNet/blob/v0.15.8/src/BenchmarkDotNet/Engines/GcStats.cs#L126-L143)
- **峰值**。`Program` 仅为 `--peak-memory ShortGrid10` 和 `--peak-memory ShortGrid100` 增加分支，其余参数交给现有 Switcher。每条命令启动新的基准进程，执行一次批次。`RunAsync` 返回后、校验 CSV 前，读取当前进程的 `Process.PeakWorkingSet64`。记录从进程启动到该读取点的驻留峰值字节，含启动、JIT 与准备成本。同规格重复时使用独立进程。校验成功才输出用例、实际 run 数及峰值。参数无效、读数不可用或输出校验失败时返回失败并给出原因。 [进程峰值定义](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.peakworkingset64?view=net-10.0) · [Linux 计数来源](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Diagnostics.Process/src/System/Diagnostics/ProcessManager.Linux.cs#L81-L95)
- **运行记录**。使用 BenchmarkDotNet 的方法名与参数定位用例，按层或用例筛选。使用报告及 worker 的实际运行时、CPU/OS 和 ISA 信息。涉及向量路径时，在计量前独立记录 worker 内的 `Vector<T>.Count`、Vector128/256/512 与相关 ISA 能力。Verification 记录源码修订、命令、用例参数、实际工作量及环境。需要保留对照时在报告内列出精选实测数据。

具体性能优化按目标筛选要测的用例和指标，命令见[运行指南](../../benchmarks/README.md#运行)。

## 清理与影响

| 区域 | 实施与核对 |
| --- | --- |
| Benchmarks 用例 | 改写 `RandomSourceBenchmarks.cs`、`StandardNormalBenchmarks.cs` 和 `RepairBenchmarks.cs` 的有效生产用例。将 `RandomMigrationBenchmarks.cs` 的四种真实 run 收敛到 `OptimizationRunBenchmarks`。 |
| 旧基准 | 删除 `BatSimdBenchmarks.cs`、`BatWorkspaceReuseBenchmarks.cs`、`CuckooRandomDiagnosticsBenchmarks.cs`、`CuckooSimdBenchmarks.cs`、`FireflyBenchmarks.cs`、`PsoBenchmarks.cs`、`RandomSourceComparisonBenchmarks.cs`、`RunGroupSchedulingBenchmarks.cs` 和 `References` 下三个旧参考。移除旧外部 RNG 对照、旧 Repair 对照及重复的 Bat Repair 用例。 |
| 运行时及发布 | Benchmarks 新增到 Experiments 的引用。Core 的 `RandomSource(ulong)` 构造入口仍由既有友元供基准使用。Algorithms 完整 run 使用其公开配置和入口。运行时打包与行为验收走现有 Release 构建和测试。 |
| 当前架构与工程文档 | ADR 批准时在 [ENGINEERING](../../../ENGINEERING.md#项目边界) 同步允许的依赖。实现引用后更新[架构概览](../../architecture/overview.md#项目与职责)与[开发者手册](../../architecture/developer-guide.md)的现状依赖图及概览中的 Benchmarks 职责。在 `docs/benchmarks/README.md` 给出用例、计量边界和运行说明，由开发者手册链接。 |
| 文档引用 | 将本 Spec「问题与动机」中的旧用例源码链接改为纯文本历史路径。历史 [RunGroup 报告](../../benchmarks/run-group-scheduling.md) 的源码链接改为文本，旧命令标明当时版本的用途，保留已记录的结果。全文搜索删除的源码路径及旧 Benchmark 类名，区分现行入口和历史记载。 |
| 用户手册、示例、XML/API 文档 | 三层生产调用按已发布契约执行。用户手册和示例的使用入口仍以运行时 API 为准，验收时对照现有行为核对。 |

## 需求与验证

功能交付核对构建、生产入口、用例注册和参数覆盖，并按功能契约执行行为测试。具体性能优化选择相关用例执行，核对进程退出状态与实际报告。

| 需求 | 验收 |
| --- | --- |
| FR-001 | 核对生产调用和计量边界，核对首版定义的 `49` 个 Core、`288` 个 Algorithms 和 `3` 个 Experiments 普通用例。运行所选用例时依定义核对实际工作量和输出。 |
| FR-002 | 核对独立耗时、托管分配和批次峰值入口。开展测量时，核对所选指标及单位。测量批次峰值时，核对独立进程的计量范围和批次工作量。 |
| FR-003 | 核对生产算法与注册集合一致，按展开后的参数核对完整矩阵。性能用例复跑时使用已记录的输入和 seed，核对实际工作量。 |
| FR-004 | 核对干净检出的发现和筛选入口及旧用例退出。执行 Release restore/build/test、格式检查、DocFX 和文档验证及自测。 |

仅在尝试具体性能优化时运行基准。根据本次优化目标选定用例、指标和环境，在相同条件下分别测量参与比较的各实现版本。Verification 记录当次环境、实际工作量和用于选择实现的结果。峰值测量使用可取得操作系统进程驻留高水位的环境。涉及特定 SIMD 能力时按平台矩阵验证。 [工程规范](../../../ENGINEERING.md#生产库基准)

风险集中在被测调用重复时的输入状态、批次 I/O 噪声及进程峰值的环境差异。运行相关用例时核对 Repair 重置、批次文件及工作量。若实际工作量与预期不符，先定位并修正用例。性能结论依赖尚未批准的生产行为变更时，退回 Spec 或 Plan 审阅。

## 架构决策

[ADR-0029](../../decisions/0029-production-benchmark-project-dependencies.md) 已批准 Benchmarks 引用 Experiments，并局部接替 ADR-0003 的 Benchmarks 职责与允许依赖。实现时新增项目引用，验收时核对现状架构与开发者文档。

## 批准记录

- 计划批准：项目作者在会话中批准本计划及 ADR-0029，并明确 Algorithms 全矩阵使用 30 次迭代。交错批次使用上述短 10 次、长 500 次的配置。
- 批准日期：2026-11-28
