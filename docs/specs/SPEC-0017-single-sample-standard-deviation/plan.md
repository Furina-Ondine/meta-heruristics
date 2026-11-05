# SPEC-0017 技术计划

## 元数据

- 状态：`Approved`
- 对应 Spec：[`spec.md`](./spec.md)
- Spec 基线提交：`87cb931b67aac1df720fc670c63d966fb9ca2880`
- 覆盖需求：`FR-001`、`FR-002`、`FR-003`
- 批准人：项目作者
- 批准日期：2026-11-05

## 当前实现调查

- [ExperimentStatistics.cs](../../../src/Metaheuristics.Experiments/Results/ExperimentStatistics.cs) 的 StandardDeviation 在样本数为一时已返回 null；该分支位于 Infinity 分类和有限值计算之前。
- DurationStatistics.StandardDeviation 及其构造参数已为 TimeSpan?。CreateDuration 仅在数值标准差有值时调用 FromTicks，均值和中位数仍经 RequireDefined 转换。
- ExperimentStatisticsCalculator.Create 当前接收完整的 ExperimentRunResult 集合，分别物化成功与可行 run 数组，再提取各指标。改为 Case 标量样本累计、结果类型内收和文件生命周期管理由 [SPEC-0016 Plan](../SPEC-0016-experiment-csv-results/plan.md) 负责，本包承接各指标标量样本的数值计算。
- CreateNumeric 会排序样本；均值与标准差使用缩放和补偿求和，Infinity 显式分类。FromTicks 使用 MidpointRounding.AwayFromZero 舍入到 tick。
- [CsvCaseOutput](../../../src/Metaheuristics.Experiments/Output/CsvCaseOutput.cs) 已把 nullable 标准差交给 [CsvFormat](../../../src/Metaheuristics.Experiments/Output/CsvFormat.cs) 格式化；null 为空字段，耗时使用毫秒 F3。
- [ExperimentRunnerTests](../../../tests/Metaheuristics.Tests/Experiments/ExperimentRunnerTests.cs) 已覆盖单样本、不同指标样本数、Infinity 和极端有限值，但断言依赖返回结果，耗时多样本预期也从返回 run 读取。[CsvOutputTests](../../../tests/Metaheuristics.Tests/Experiments/CsvOutputTests.cs) 已覆盖部分空字段行为；确定 tick 样本的数值测试需要直接使用内部统计入口。

## 方案选择

沿用内部 nullable 统计和既有数值算法。数值标准差使用 double?，耗时标准差使用 TimeSpan?，CSV 只负责格式化。统计直接消费各指标的标量样本，不增加公共统计接口、模式开关或测试专用包装。

## 目标职责模型

| 概念 | 处理 |
| --- | --- |
| 样本筛选与累计 | SPEC-0016 负责成功/可行口径、标量样本与状态计数 |
| 数值及耗时计算 | 内部统计计算器负责实际样本数、nullable、Infinity、缩放及 tick 转换 |
| 汇总格式化 | CSV 输出复用内部统计结果，null 留空，耗时沿用毫秒 F3 |
| 结果生命周期 | SPEC-0016 负责当前 run 处理、Case 收尾和存储释放 |

## 实现与行为

1. 在 Case 汇总实际使用的内部数值与耗时标量入口执行统计，测试通过已有 InternalsVisibleTo 访问这些入口；不再为数值测试组装完整 run 结果。
2. 根据当前指标样本数判断空样本和单样本。空样本保留缺失统计及零样本数；单样本保留均值、中位数和极值，标准差为 null。
3. 保留 StandardDeviation 的单样本优先分支；两个及以上样本继续显式分类 Infinity，并沿用 n - 1 分母、有限值缩放和补偿求和。
4. CreateDuration 保留 nullable 标准差的条件转换。仅定义的标准差进入 FromTicks，其他适用耗时统计继续沿用现有 RequireDefined 与 tick 舍入。
5. NumericStatistics、DurationStatistics 等实际保留的统计容器由 SPEC-0016 内收为内部类型；本包维持数值字段含义，不增加公共 API。
6. CSV 从同一内部统计结果写出标准差。缺失值为空，有限零值仍为数值零；不从已格式化的逐 run 文本重新计算统计。

## 信任和验证设计

| 输入或结果 | 验证位置 | 保护的不变量与失败语义 |
| --- | --- | --- |
| 各指标样本数 | 内部统计入口 | 使用实际样本集合长度，不以成功 run 总数替代目标样本数 |
| Infinity 与有限样本 | 既有指标计算器 | 先分类后运算；无定义为 null，有限中间运算不溢出为 NaN |
| 耗时标准差 | CreateDuration / FromTicks | null 不参与非空转换；有值保留现有 tick 舍入 |
| CSV 缺失值 | 汇总输出 | null 留空，与数值零及格式化后的 0.000 区分 |

## 替代与清理计划

- 清除单样本标准差为零和耗时标准差必有值的断言及注释；保留多相同有限样本为零的验证。
- 将数值回归从返回结果断言迁到内部标量统计测试；使用 CSV 验证实验入口的集成行为。结果类型删除和生命周期测试归 SPEC-0016。
- 搜索 StandardDeviation、单样本、single sample 和 RequireDefined，核对源码、测试、示例与当前指南中的数值含义。
- 文件读取示例把空标准差保留为缺失值，不通过默认值填零；移除统计注释中要求公开结果属性的内容由 SPEC-0016 统一处理。

## 连带影响矩阵

| 区域 | 处理及依据 | 验证证据 |
| --- | --- | --- |
| Core / Algorithms | 评估域、单次执行、算法和依赖保持现有契约 | Release 回归 |
| Experiments | 内部数值入口、nullable 耗时转换、CSV 标准差字段 | 标量单测与 CSV 测试 |
| Tests | 单/多/空样本、Infinity、极端有限值、确定 ticks 及不同指标样本数 | 自动化测试 |
| Examples | 文件读取示例保留空标准差，与零值区分 | 教程与读取脚本 |
| Benchmarks | 无新增性能主张，沿用现有数值算法；无需新增基准 | 代码审查 |
| 注释 | 内部统计说明单样本与 Infinity 的未定义规则；公共结果入口由 SPEC-0016 处理 | 注释审查与 DocFX |
| [用户手册](../../guides/user-guide.md) | “NaN 与 Infinity”和实验统计说明单样本空字段及多样本零值 | 与测试对照 |
| [API Overview](../../api/overview.md) | 统计类型与结果入口的可见性由 SPEC-0016 统一同步，本包核对数值链接 | DocFX 引用检查 |
| [架构概览](../../architecture/overview.md) | “数值、随机与 SIMD 现状”保留 nullable 原则并链接本规格；数据流和所有权由 SPEC-0016 同步 | 现状文档核对 |
| [开发者手册](../../architecture/developer-guide.md) | 统计职责仍归 Experiments；数值规则直接引用本规格 | 文档审查 |
| [ENGINEERING](../../../ENGINEERING.md) | 数值域、责任边界与性能规则保持适用 | 文档审查 |
| Spec / ADR 索引 | SPEC-0001 的单样本替代映射指向本包；ADR-0015 数值规则继续有效 | 文档验证器 |

## 需求—验证设计

| 需求 | 自动化测试 | 层级与预期证据 |
| --- | --- | --- |
| FR-001 | 有限值、正负 Infinity 单样本；四类指标标准差均缺失，其余统计保留；目标与成本指标样本数不同 | 内部标量统计单测与 CSV 集成 |
| FR-002 | 确定 tick 样本的单样本缺失、多样本标准差和舍入；CSV 空字段与 0.000 | 内部耗时计算与汇总格式测试 |
| FR-003 | 空样本；多个相同有限值；已知非零标准差；单侧及相反 Infinity；极端有限值 | 数值回归及 CSV 读取 |

耗时计算使用确定的 tick 标量直接测试。例如样本 [10000, 30000] ticks 的样本标准差经现有舍入为 14142 ticks，验证转换后再验证毫秒 F3 输出。单样本核对 null，多相同耗时样本核对零。不得从已舍入为三位小数的 runs.csv 耗时反推精确的内部标准差，也不以机器墙钟速度设断言阈值。

有限值测试保留现有极端样本结果：同为 double.MaxValue 的样本标准差为零，正负 double.MaxValue 的样本标准差允许为正 Infinity。多样本含目标 Infinity 时标准差为 null，均值、中位数和极值按 SPEC-0001 的当前规则核对。

实验集成通过输出文件验证四类标准差、实际样本数和缺失值，不依赖实验返回对象。SPEC-0016 负责统计筛选、文件生命周期与本包结合后的整体验收；本包 Verification 记录数值证据并链接集成结论。

实施完成后进行两轮独立审查：先做普通缺陷 review，再做过度防御、结构精简和可读性专项 review。审查发现的问题落实修复，并复查受影响的测试和说明。

测试、教程执行及日志整理交给 Luna；负责人审查命令、退出码、失败信息和最终证据。工程验证包括 Release restore/build/test、格式检查、文档验证器、DocFX 和受影响教程：

```powershell
dotnet restore Metaheuristics.NET.slnx
dotnet build Metaheuristics.NET.slnx --configuration Release --no-restore
dotnet test Metaheuristics.NET.slnx --configuration Release --no-build
dotnet format Metaheuristics.NET.slnx --verify-no-changes --no-restore
pwsh ./eng/verify-documentation.ps1
dotnet docfx docfx.json --warningsAsErrors
dotnet run --project examples/Metaheuristics.ExperimentTutorial/Metaheuristics.ExperimentTutorial.csproj --configuration Release
```

Verification 逐项记录 FR-001/FR-002/FR-003、两轮审查和最终文档核对；文档核对说明实际更新位置，或给出无需修改的具体理由。

## 风险和退回条件

主要风险是数值标准差已为 null 而耗时转换仍要求有值，以及把不同指标样本数错误地统一为 Case 成功数。内部标量测试覆盖转换和数值计算，CSV 集成覆盖筛选后的实际字段。若需要改变数值域、统计定义或耗时精度，退回 Spec；结果生命周期和公共入口变化由 SPEC-0016 管理。

## ADR 判断

数值计算遵循 ADR-0015 的 nullable、Infinity 分类和有限值缩放决策，不新增数值 ADR。结果所有权、公共结果层和文件输出决策由 SPEC-0016 的 ADR 设计负责。
