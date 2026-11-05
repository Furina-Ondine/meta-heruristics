# SPEC-0016 技术计划

## 元数据

- 状态：`Draft`
- 对应 Spec：[`spec.md`](./spec.md)
- Spec 基线提交：`87cb931b67aac1df720fc670c63d966fb9ca2880`
- 覆盖需求：`FR-001`、`FR-002`、`FR-003`、`FR-004`、`FR-005`、`FR-006`、`FR-007`、`FR-008`、`FR-009`、`FR-010`、`FR-011`、`FR-012`、`NFR-001`
- 批准人：—
- 批准日期：—

## 当前实现调查

调查基线为 `f6f69b341934a7beb1fcc4dfbbd001d1363f1c98` 的运行时代码。

- [ExperimentCase](../../../src/Metaheuristics.Experiments/Configuration/ExperimentCase.cs) 保存强类型配置和 Group 工厂，没有输出条件 map。
- [ExperimentExecutionOptions](../../../src/Metaheuristics.Experiments/Configuration/ExperimentExecutionOptions.cs) 配置并发和 seed，没有文件输出选项。
- [ExperimentRunner](../../../src/Metaheuristics.Experiments/Execution/ExperimentRunner.cs) 创建 Group 计划及 Worker，使用 CaseResultBuilder 保留完整 run 与位置快照，返回 ExperimentResult。首次创建和异常重建、执行状态归纳需要结合目标生命周期重新安排。
- [结果层](../../../src/Metaheuristics.Experiments/Results/ExperimentResults.cs)及 [BestPositionMatrix](../../../src/Metaheuristics.Experiments/Results/BestPositionMatrix.cs) 为公开内存结果入口，没有本地 CSV 输出模块。
- [统计计算器](../../../src/Metaheuristics.Experiments/Results/ExperimentStatistics.cs) 从完整 run 集合提取成功样本；目标指标尚未限定为成功且可行。单样本标准差为零，耗时标准差为非 nullable TimeSpan。
- [现有测试](../../../tests/Metaheuristics.Tests/Experiments/ExperimentRunnerTests.cs)和[教程](../../../examples/Metaheuristics.ExperimentTutorial/Program.cs)消费返回结果。

## 必须实现的目标

需求层保持文件输出必选、RunAsync 返回 Task、当前 run 处理后释放完整数据、Case 只累计必要统计标量。正常完成与协作取消完成保存收尾；I/O 失败与计算失败分别处理。详细公共行为以 Spec 为准。

有限缓冲是一项内存和保存边界要求，不预先指定自制 byte[]、CSV 专用缓冲类、后台队列或缓存层数。具体机制、参数、职责和验证方法须通过下列技术澄清确定。

## 缓冲机制与写入策略

### 候选方案

| 候选 | 数据路径 | 需要核实的取舍 | 当前判断 |
| --- | --- | --- | --- |
| FileStream 内建字节缓冲 | 当前记录格式化及 UTF-8 编码后直接 Write，文件流合并小写入 | 每条记录的字符串/字节分配、默认容量是否足够、收尾及错误处理 | 首先讨论的简单基线 |
| StreamWriter 与 FileStream | CSV 字段或行交给标准文本 writer，编码器和流管理字符/字节缓冲 | 编码与 CSV 转义的职责，字符缓冲是否符合 FR-006 当前字节表述，两层标准缓冲的实际成本 | 待讨论 |
| 自制字节缓冲 | 已编码记录复制到额外数组，再提交标准流 | 标准库无法满足的具体约束、额外复制和状态、相同 Flush 策略下的实际收益 | 必要性尚未成立 |

FileStream 的缓冲容量与 Flush 策略是两个不同变量。每条记录 Write 不代表每条记录 Flush，也不代表每次发生底层文件写入。比较必须先控制刷新策略，再讨论是否需要额外缓冲实现。

### 必须明确的边界

1. CSV 格式化是否先生成一条完整 UTF-8 记录，还是逐字段交给文本 writer；分别说明临时分配及错误发生时的记录边界。
2. 谁唯一拥有文件流和编码器，何时打开、何时关闭；避免只为转发 Write/Flush 再增加没有独立职责的类型。
3. 正常运行依赖标准缓冲的容量触发还是有额外刷新要求。当前需求允许丢失未完整写出的近期记录，没有逐 run 可见性或断电持久化要求。
4. 正常完成和协作取消如何排空并关闭；写入、Flush 和 Dispose 同时失败时如何保留主要异常并释放其他 Case 的资源。
5. 输出只持有当前格式化数据及有限缓冲，不持有 Summary、位置、Trace、Exception 或完整 run 对象队列。

### 保存完成与恢复

Write、排出进程内缓冲、操作系统缓存和持久化到设备是不同边界。Plan 必须明确承诺哪一层，不用“写入成功”概括全部层次，也不以每条 Flush 作为默认实现。

CSV 完整记录的识别由格式和读取约定定义，不依赖自制 buffer 保证写入原子性。正常收尾写完余量；进程终止后只使用已完整保存的记录、轨迹和汇总。具体编码、LF、引号、位置非有限分量及相对轨迹路径在选定编码方案后统一规定。

## 结果、统计与并发职责

- Core 继续拥有单次运行、Summary、Trace 与借用位置，Experiments 在下一次 Reset 或重建前完成必要读取。
- Case 统计只保留状态计数、成功 run 的成本标量及成功且可行的目标值；精确中位数所需标量空间允许随样本量增长。汇总后释放。
- 决定共享 Case 写入与统计由同一临界区还是其他简单方式串行化，解释如何避免记录交错及重复汇总；不为此预建后台结果通道。
- 首次创建及失败重建应共用必要流程；稳定 run 身份、Group 映射、seed 和启动事实各有单一来源。取消补齐所需的最少进度状态待明确，不先固定具体数组或累计器类型。
- I/O 异常越过计算失败处理，停止投放、协作取消并等待其他 Worker 后传播；不能据此重建 Optimizer。
- 汇总计算只执行一次，由文件格式化复用。数值定义与耗时 nullable 转换由 [SPEC-0017 Plan](../SPEC-0017-single-sample-standard-deviation/plan.md)协调。

## API、文件及类型设计

以下目标已经明确，签名和内部类型组成仍需逐项澄清：

- 执行入口返回 Task，输出位置为必需输入；配置错误在工厂前报告。
- 条件 map 从实际配置取得信息，默认 ToString/null 语义及启动时文本一致性按 FR-003 落实。
- 批次/Case 目录、runs.csv、summary.csv 与独立轨迹分别承载来源、逐 run 结果及 Case 汇总，已有产物不覆盖。
- 数值、时间单位、缺失值和位置 JSON 对外保持一致；格式细节集中维护，不在 writer 和统计流程重复定义。
- 删除公开完整结果层和位置矩阵；仅为内部数据传递保留有必要的类型。class、record、struct 根据身份、相等性、复制和生命周期选择，不按“DTO”标签统一决定。

## 方案选择所需证据

先评价简单标准库方案能否满足正确性、生命周期和错误边界。没有具体缺口时，不以增加自制缓冲或测量框架作为起点。

若需要成本比较：

- 基线必须包含直接使用标准缓冲、且不逐 run Flush 的路径。
- 同一编码、序列化、输出内容、同步方式及刷新策略下比较容量或缓冲实现；逐 run Flush 只能作为刷新策略的单独对照。
- 分清格式化分配、额外复制、写入调用、最终排空和完整实验墙钟；不能将“少 Flush”的收益归因于某个自制类。
- 代表性端到端证据使用实际算法与可比 seed/预算；合成负载仅用于隔离局部问题。
- 仅保留支持具体结论的必要数据、环境、源码身份和复现命令。验收结果在 Verification 集中记录，不用多个 passed 摘要替代原始观测或可运行验证。

本 Draft 不授权实施或新性能实验。选定方案及可观察边界形成完整 Plan 并获批准后，再拆分 Tasks。

## 需求—澄清与验证映射

| 需求 | 技术决策与验收范围 |
| --- | --- |
| FR-001 | 必需配置、批次/Case 文件组织及新建不覆盖 |
| FR-002 | 稳定身份、四类状态、约束/计数/耗时及缺失值 |
| FR-003 | 条件关联、文本转换时机、列名冲突与 CSV 转义 |
| FR-004 | 借用位置在 Reset 前读取、保存开关和 JSON 编码 |
| FR-005 | 采集/保存分离、逐点轨迹与完整引用 |
| FR-006 | 标准库/自制缓冲选择、刷新边界、排空及完整记录恢复 |
| FR-007 | Case 独立收尾、汇总一次及标量释放 |
| FR-008 | 样本筛选、精确中位数、实际样本数及稳定数值计算 |
| FR-009 | 外部标准工具读取与 30+70 原始样本合并 |
| FR-010 | Task 入口、完整结果删除与对象持有范围 |
| FR-011 | 唯一创建流程、启动/进度状态、Group 映射及取消补齐 |
| FR-012 | 计算与保存异常边界、等待退出、主要异常和资源释放 |
| NFR-001 | 结果一致性、真实算法对照与明确的成本边界 |

## 文档与决策影响

| 入口 | 选定方案后的处理 |
| --- | --- |
| [架构概览](../../architecture/overview.md) | 核对重复实验数据流、文件/标量所有权、收尾、错误和限制；实现前维持当前内存结果现状 |
| [用户手册](../../guides/user-guide.md)及[教程](../../../examples/Metaheuristics.ExperimentTutorial/Program.cs) | 实现后改用必需输出与文件消费，明确缺失、统计、取消和保存行为 |
| [API Overview](../../api/overview.md)及源码 XML | 随选定公共签名更新入口、异常与生命周期契约 |
| [开发者手册](../../architecture/developer-guide.md) | 按实际组件更新职责、状态、源码地图和扩展边界 |
| [README](../../../README.md) | 核对能力摘要与导航 |
| [ENGINEERING](../../../ENGINEERING.md) | 依赖、工厂、隔离、随机性及数值规则继续适用；按实际变化核对 |
| Spec/ADR 索引 | 区分已批准目标与实现状态；[ADR-0028](../../decisions/0028-file-owned-experiment-results.md)解释文件所有权，不预定自制缓冲组件 |

## 待决事项

先澄清标准缓冲、CSV 编码和 Flush 的分工，再确定最少组件、并发/收尾状态以及必要验证。未经批准，不把候选实现、容量或测量结论写成选定方案。
