# SPEC-0016 验证报告

## 元数据

- Spec：[`spec.md`](./spec.md)
- Plan：[`plan.md`](./plan.md)
- Tasks：[`tasks.md`](./tasks.md)
- 验证日期：2026-11-28
- 最终结果：`Passed`

文件行为测试通过。外部读取与性能测量单独记录在本报告。

## 需求覆盖

| 需求 | 实现位置 | 测试或基准 | 文档 | 结果 |
| --- | --- | --- | --- | --- |
| FR-001 | `ExperimentCsvOutput.ClaimBatch` | `ExperimentFileOutputTests` 检查两张共享主表、空目录冲突、显式争用与自动标识 | 用户手册执行章节 | Passed |
| FR-002 | `ExperimentCsvOutput.WriteRunAsync` | 文件测试检查稳定身份、种子、状态及缺失字段；审查终止原因、数值和异常信息的格式化 | 用户手册读取结果章节 | Passed |
| FR-003 | `ExperimentCsvOutput.PrepareCases` | 条件并集、排序、缺失、多行转义和保留列测试 | 教程条件与用户手册 | Passed |
| FR-004 | `ExperimentRunner.ExecuteRunAsync`、`CsvFormat.AppendPosition` | CSV 内 JSON 解析，保留有限值及三种非有限分量 | 用户手册读取代码 | Passed |
| FR-005 | `ExperimentCsvOutput.WriteTracedRunAsync` | 独立轨迹定位、固定表头和路径冲突测试 | 用户手册结果生命周期 | Passed |
| FR-006 | `ExperimentCsvOutput` 的标准缓冲与文件生命周期 | 运行中打开主表，强制退出后重读完整前缀，并检查截断的引号字段 | 用户手册结果生命周期 | Passed |
| FR-007 | `ExperimentRunner.RecordAsync`、`CaseState` | Case 状态与取消补齐测试；审查单次汇总所有权与汇总后释放 | 架构概览和开发者手册 | Passed |
| FR-008 | `CaseState`、`ExperimentStatisticsCalculator` | 实际可行样本数、列选择和 SPEC-0017 数值测试 | 用户手册统计口径 | Passed |
| FR-009 | 两张主表记录批次与 Case 身份 | Python 标准库合并 30+70 条明细并保留来源 | 用户手册跨批次读取 | Passed |
| FR-010 | `ExperimentRunner.RunAsync`、`ExecuteRunAsync` | `Task` 契约、借用位置、保存失败与调用方取消同时发生、保存失败使在途 Group 停止且无需取消补齐；审查维度约束及数据持有范围 | API Overview、架构概览及开发者手册 | Passed |
| FR-011 | `ExperimentRunner.CreatePlans`、`ExecuteGroupAsync` | 映射 `[0,0,0,1,1]`、并发限额与实际峰值、失败重建和三类取消测试 | 用户手册并发与失败章节 | Passed |
| FR-012 | `ExperimentCsvOutput.CreateAsync` | 输出配置、条件名与批次冲突都在工厂开始前失败 | 用户手册失败章节 | Passed |
| NFR-001 | Group 计划、逐 run 编码与 CSV 提交 | 100 条明细的 seed、目标值和位置与直接 `OptimizationRunner.Execute` 逐条相同 | 用户手册随机性与读取代码 | Passed |

测试入口为 `Metaheuristics.Tests.Experiments` 下的 `ExperimentRunnerTests`、`ExperimentFileOutputTests` 和 `ExperimentOutputContractTests`。

## 外部读取与数据一致性

- Python 标准库 `csv` 和 `json` 合并同一条件的 30 次与 70 次批次。100 条记录保留各自的 `batch_id`，每条的 seed、目标值及位置与 PSO 单次直接执行一致。使用 Sphere、维度 5、种群 20 和 50 次迭代，seed 从 `440001` 起。
- 让单 Group 批次在求解中暂停，以兼容写句柄的共享方式读取主表。计时副本在终止前后均读出 222 条完整的 `Succeeded` 明细，追加带换行的未闭合引号字段后仍读出 222 条。

## 代表性批次成本

Windows 11 build 26200、AMD Ryzen 7 9800X3D（16 个逻辑处理器）、x64 .NET 10.0.11、SDK 10.0.400。两个负载均使用 Sphere/PSO、初始化和 Clamp 边界 `[-5, 5]`、固定迭代数及全局并发上限 8。保存位置和默认汇总，关闭轨迹。另执行一个并发度为 1 的预热 run，维度 2、种群 8、迭代上限 1、seed `123456`。

| 负载 | 配置与实际 run 数 | 批次平均耗时（范围） | 平均托管分配 | 最终关闭 |
| --- | --- | ---: | ---: | ---: |
| 短 run 网格 | 维度 2–11、种群 16–52 步长 4、迭代上限 4–13 的笛卡尔积。1,000 Case，每 Case 10 runs，seed `220001`–`220010`，Case 上限 1 | 210.996 ms（177.003–268.412） | 41,843,619 B | 0.228 ms |
| 典型长 run | 维度 30、种群 50、迭代上限 500。1 Case，30 runs，seed `330001`–`330030`，Case 上限 4 | 86.681 ms（81.326–94.405） | 474,699 B | 0.212 ms |

完整批次及分配为三个 Release 进程样本，计入文件关闭。短、长两种负载的批次平均耗时样本标准误分别为 28.870 ms 和 3.957 ms，按样本标准差除以样本数的平方根计算。分配取进程在 `RunAsync` 前后的托管分配计数差。最终关闭为采用相同源码的隔离副本，在 `ExperimentCsvOutput.DisposeAsync` 入口和出口计时各一次，包含两个 writer 的关闭。旧基线只返回内存结果，没有可比的同内容文件路径。本表记录首版成本，无加速比或跨平台性能结论。

源基线 `83d1d604459a31fdacceb35d9855e701552ea77a`。当时被测的未提交源码由 `experiment-csv-runtime-final.patch` 标识，SHA-256 `0cfaa73a745cc193b95f1b46666f983da8af6e59697c58f5d9adc53c1174ee99`，已核对可反向应用至当时的工作区。实测 Release Experiments DLL SHA-256 `4fb94b082de5d50a5a2e625edf8a0f3c2b18b319487a9ee9f257d6c265a644d7`。

以下为当时从探针目录执行的命令。补丁及探针只存在于本地验证材料，单独克隆仓库无法复现这组实测。

```powershell
dotnet build uninstrumented/Spec0016ProbeUninstrumented.csproj -c Release --no-restore
1..3 | ForEach-Object {
    dotnet uninstrumented/bin/Release/net10.0/Spec0016ProbeUninstrumented.dll "final-verified-0$_"
}
python verify_csv.py final-verified-01
./PrepareInstrumentedExperiments.ps1
dotnet build instrumented-experiments/Metaheuristics.Experiments.Instrumented.csproj -c Release --no-restore
dotnet build instrumented-probe/Spec0016ProbeInstrumented.csproj -c Release --no-restore
dotnet instrumented-probe/bin/Release/net10.0/Spec0016ProbeInstrumented.dll final-verified-drain
python live_kill.py instrumented-probe/bin/Release/net10.0/Spec0016ProbeInstrumented.dll final-verified-kill
```

## 工程检查

```powershell
dotnet restore Metaheuristics.NET.slnx --property:NuGetAudit=false
dotnet build Metaheuristics.NET.slnx --configuration Release --no-restore
dotnet test Metaheuristics.NET.slnx --configuration Release --no-build
pwsh -NoProfile -File ./eng/test-documentation-verifier.ps1
pwsh -NoProfile -File ./eng/verify-documentation.ps1
dotnet docfx docfx.json --warningsAsErrors
dotnet format Metaheuristics.NET.slnx --verify-no-changes --no-restore
```

- Release 构建无警告及错误，测试 232/232 通过。独立基线快照里的返回类型测试按预期失败，旧入口返回 `Task<ExperimentResult>`；同一断言在当前实现通过。
- 文档验证及自测、DocFX 和格式检查通过。运行两个示例并用 `Import-Csv` 检查行数：完整示例 16 条明细、4 条汇总，实验教程四批次分别为 3/1、12/4、6/2、6/2。

## 现状文档核对

| 文档/章节 | 最终处理 | 更新位置或无需更新的理由 |
| --- | --- | --- |
| [架构概览](../../architecture/overview.md) | 已更新 | 项目职责表、重复实验、所有权和已知限制改为批次文件与 Case 标量，说明协作取消及保存异常。 |
| [用户手册](../../guides/user-guide.md) | 已更新 | 实验章节使用必需输出、条件列和外部 CSV/JSON 读取；补充旧结果 API、并发参数及工厂区间迁移。 |
| [开发者手册](../../architecture/developer-guide.md) | 已更新 | 同步计划/Case/输出职责、当前调度、借用位置、游标补齐与源码链接。 |
| [RunGroup 调度基准](../../benchmarks/run-group-scheduling.md) | 已更新 | 标明固定 Worker 和同步计算体属于当时的测量，直接链接当前批次成本。历史测量值保留。 |
| [API Overview](../../api/overview.md) | 已更新 | 结果导航改为输出选项、运行入口和两份 CSV。公共配置及 `RunAsync` 的 XML 随签名更新。 |
| [README](../../../README.md) | 已更新 | 重复实验能力与入口指向批次目录。 |
| [实验教程](../../../examples/Metaheuristics.ExperimentTutorial/Program.cs)、[完整示例](../../../examples/Metaheuristics.Examples/Program.cs) | 已更新 | 运行后打印批次目录；教程保存实际配置对应的条件。 |
| [ENGINEERING](../../../ENGINEERING.md) | 已更新 | 性能章节同步 `CaseMaxConcurrency`；项目依赖、Optimizer 隔离及 seed 协议继续适用。 |
| [Spec 索引](../README.md) | 已更新 | 本包与单样本标准差包同步记录验收状态。 |
| [ADR 索引](../../decisions/README.md)、[ADR-0028](../../decisions/0028-file-owned-experiment-results.md) | 无需更新 | 索引已直达本包和 ADR-0028；当前文件、Core 借用位置和计算失败/I/O 异常职责符合已批准决定。 |

## 实现审查

- 独立正确性审查核对 Group 区间和 seed、取消补齐、失败重建、并发写入与统计筛选，未发现阻塞问题。
- 单独的过度防御、结构与可读性审查移除了 Case 对正维度的重复检查。Core 在 `ContinuousProblem` 构造时保证正维度，Case 校验跨 Group 和重建时的维度一致性。Case 状态的构造只接收计划次数与指标选择。
- Crapper 首轮识别出两个 Runner 方法的 CRAP 为 12。同步环境创建和同步求解各自提取，求解失败统一分类为普通失败、调用方取消或循环停止。保存仍在计算异常处理之外。最终 `ExecuteRunAsync` 分数 5.0，`ExecuteGroupAsync` 分数 9.0，Experiments 模块的最高分为 9.4。Release 回归包括两个 Group 之间的保存故障协作停止。
- Dryer 发现相似度 0.842 的一处候选，来自 `ExperimentGroupSetup` 与 `ExperimentExecutionOptions` 各自校验构造参数的空值表达式。两个构造器验证不同输入，没有需要共用的规则。

## 未解决问题

- 代表性负载和外部读取探针尚缺随仓库或稳定档案保留的复现材料。以上数据保留为已执行的本机观测。
- FR-010 的 Case 维度一致性与失败位置长度路径采用源码审查，缺少直接的文件回归断言。
