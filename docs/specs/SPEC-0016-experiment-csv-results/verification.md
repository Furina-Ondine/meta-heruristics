# SPEC-0016 验证报告

## 元数据

- Spec：[`spec.md`](./spec.md)
- Plan：[`plan.md`](./plan.md)
- Tasks：[`tasks.md`](./tasks.md)
- 验证日期：2026-11-05
- 最终结果：`Pending`
- Approved Spec 基线：`87cb931b67aac1df720fc670c63d966fb9ca2880`
- Approved Plan 与所有权决策：`f6f69b341934a7beb1fcc4dfbbd001d1363f1c98`

## 实现与需求覆盖

[ExperimentRunner](../../../src/Metaheuristics.Experiments/Execution/ExperimentRunner.cs) 要求输出配置并返回 Task；[CaseExecution](../../../src/Metaheuristics.Experiments/Execution/CaseExecution.cs) 统一串行化当前 run 保存、状态和标量累计。[CsvCaseOutput](../../../src/Metaheuristics.Experiments/Output/CsvCaseOutput.cs) 直接格式化当前 run，缓冲只持有字节。公开结果层、位置矩阵和整批结果槽已删除。

以下用例见 [运行回归](../../../tests/Metaheuristics.Tests/Experiments/ExperimentRunnerTests.cs)、[文件集成](../../../tests/Metaheuristics.Tests/Experiments/ExperimentOutputIntegrationTests.cs)与[格式测试](../../../tests/Metaheuristics.Tests/Experiments/CsvOutputTests.cs)。工程验证完成后统一确认结果。

| 需求 | 实现位置 | 测试或基准 | 文档 | 结果 |
| --- | --- | --- | --- | --- |
| FR-001 | OutputOption、CsvExperimentOutput | 必需输出、非法配置、路径碰撞、不覆盖、四进程批次认领 | 用户手册保存与读取；Plan 文件布局 | Pending |
| FR-002 | CsvCaseOutput、CsvFormat | 四类状态、缺失字段、完整 ulong、约束、停止原因及 F3；Core 对照 | 用户手册统计；格式表 | Pending |
| FR-003 | ExperimentCase、SnapshotConditions | 关联复制、列序、一次转换、null/culture/中文/引号/换行；工厂前失败 | 用户手册实际条件；公共 XML | Pending |
| FR-004 | WriteRun、Position | 列开关、非有限 JSON、Reset/重建稳定性、长度/维度；Python 对照 | SavePosition XML；用户手册位置 | Pending |
| FR-005 | WriteTrace | 采集/保存四组合、点对照、失败不提交引用 | SaveTrace XML；用户手册轨迹 | Pending |
| FR-006 | CsvBufferedWriter、Complete | 容量、超大行、余量及故障；真实终止与逐字节截断 | Plan 写入与中断边界；读取脚本 | Pending |
| FR-007 | CaseExecution.Complete/ReleaseSamples | Case 提前可读、取消/预取消补齐、样本受控引用 | 架构所有权；用户手册生命周期 | Pending |
| FR-008 | ExperimentStatisticsCalculator | 可行目标/全部成功成本、无样本、单可行、Infinity/极端值、确定 ticks | 用户手册统计；SPEC-0017 | Pending |
| FR-009 | Tutorial、read_results.py | 30+70 原始样本及来源、Python 重算和 Core 参考 | 用户手册跨批次合并 | Pending |
| FR-010 | Task 入口、CaseExecution | 公共结果类型删除；完整 run/位置/轨迹/异常和标量样本受控引用 | 架构生命周期；API 地图 | Pending |
| FR-011 | ExecutePlan、Group offset/计数 | 初建/重建失败、各阶段取消、维度、[0,0,0,1,1]、并发唯一性、稳定 seed | 开发者手册执行/状态 | Pending |
| FR-012 | Worker 错误边界、Dispose | I/O 不重建、取消并等待 Worker、Write/Flush/Dispose 故障优先级与释放 | Runner XML；用户手册保存错误 | Pending |
| NFR-001 | Core 独立参考、OutputHarness | 固定预算互操作、完整墙钟/写入器成本、分配及资源诊断 | evidence；计时边界及限制 | Pending |

## 工程验证与成本证据

最终源码固定后记录工程命令、退出码、测试数量、环境和成本报告。单次 Duration 只覆盖 Core 执行，完整墙钟包括准备、调度与最终排空。

## 两轮审查

普通正确性 review 发现两项 P2：跨进程批次命名竞态、测量目录复用时混入历史样本。前者改用 CreateNew 临时 claim 后复核通过；后者正在修正测量样本定位。

随后独立的过度防御、结构精简与可读性 review 发现两项 P3：条件字典重复判重、重复的字节写入器测试。保留有效边界检查，删除重复代码。最终处置与复测待工程验收确认。

## 现状文档核对

| 文档/章节 | 最终处理 | 更新位置或无需更新的理由 |
| --- | --- | --- |
| [架构概览](../../architecture/overview.md) | 已更新 | 项目职责、重复实验数据流、所有权与生命周期、数值及已知限制说明文件持有结果、Case 标量统计、保存错误与中断边界。 |
| [用户手册](../../guides/user-guide.md) | 已更新 | Experiments 配置、保存与读取、统计和错误处理采用必需输出与 Task；链接实际条件、标准库读取及 30+70 教程。 |
| [开发者手册](../../architecture/developer-guide.md) | 已更新 | 接入 Experiments、职责图和源码地图采用当前 run 提交、Case 统计、文件生命周期及计算/保存异常边界。 |
| [API Overview](../../api/overview.md) | 已更新 | 增加输出选项与执行入口，移除公开结果、矩阵和统计容器；成员契约以源码 XML 为准。 |
| [README](../../../README.md) | 已更新 | 实验能力摘要和导航指向文件保存与消费，不复制列格式契约。 |
| [示例](../../../examples/Metaheuristics.ExperimentTutorial/Program.cs) | 已更新 | 四种实验直接 await；条件来自实际配置，--merge-demo 生成 30+70 批次，读取脚本显式选择批次和 Case。 |
| [ENGINEERING](../../../ENGINEERING.md) | 无需更新 | Experiments 仍只依赖 Core；显式配置/工厂、Group 隔离、随机性、数值域及性能证据规则继续成立，未改变持续工程规则。 |
| [Spec 索引](../README.md)、[SPEC-0001](../SPEC-0001-evaluation-special-values/spec.md)、[ADR 索引](../../decisions/README.md) | 已更新 | 结果与样本筛选直接指向本包，单样本规则指向 SPEC-0017；ADR-0028 接替文件所有权，旧 ADR 在状态区明确被替代范围。 |

## 未解决问题

最终源码工程验证、成本证据与审查修复的复测尚在执行；完成前不宣告验收通过。
