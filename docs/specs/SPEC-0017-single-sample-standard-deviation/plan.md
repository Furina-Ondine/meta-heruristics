# SPEC-0017 技术计划

## 元数据

- 状态：`Draft`
- 对应 Spec：[`spec.md`](./spec.md)
- Spec 基线提交：`87cb931b67aac1df720fc670c63d966fb9ca2880`
- 当前实现调查基线：`f6f69b341934a7beb1fcc4dfbbd001d1363f1c98`
- 覆盖需求：`FR-001`、`FR-002`、`FR-003`
- 批准人：—
- 批准日期：—

## 当前实现调查

- [ExperimentStatistics.cs](../../../src/Metaheuristics.Experiments/Results/ExperimentStatistics.cs) 包含公开统计容器和内部 ExperimentStatisticsCalculator。Create 接收完整的 ExperimentRunResult 集合，筛选全部成功 run，再从各 run 的 Summary 提取目标值、迭代数、评价次数和耗时；目前目标值没有按最终可行性筛选。
- NumericStatistics.StandardDeviation 使用 double?，但单样本分支返回零。DurationStatistics.StandardDeviation 及构造参数使用非空 TimeSpan，CreateDuration 经 RequireDefined 强制取得数值标准差后转换为耗时。
- CreateNumeric 对样本排序；均值和标准差使用缩放及补偿求和，Infinity 显式分类。FromTicks 以 MidpointRounding.AwayFromZero 舍入到 tick。无成功 run 时，Case 各项指标统计为 null。
- [ExperimentRunner](../../../src/Metaheuristics.Experiments/Execution/ExperimentRunner.cs) 返回完整实验结果；[ExperimentResults.cs](../../../src/Metaheuristics.Experiments/Results/ExperimentResults.cs) 保存 run、Case 和批次结果。[ExperimentRunnerTests](../../../tests/Metaheuristics.Tests/Experiments/ExperimentRunnerTests.cs) 通过返回对象检查有限值、Infinity 和基本样本统计。
- 当前没有 CSV 输出模块、文件集成测试或独立的标量统计测试入口。[实验教程](../../../examples/Metaheuristics.ExperimentTutorial/Program.cs) 消费内存结果。
- 与目标的差异是单样本标准差仍为零，耗时转换无法保留未定义值；样本范围及文件生命周期由 [SPEC-0016](../SPEC-0016-experiment-csv-results/spec.md) 定义，其技术衔接需与 [SPEC-0016 Plan](../SPEC-0016-experiment-csv-results/plan.md) 一起澄清。

## 方案选择

| 方案 | 优点 | 成本与待确认事项 | 是否采用 |
| --- | --- | --- | --- |
| 以现有计算器为数值修改点，再衔接 SPEC-0016 的输入与输出 | 数值变化容易与现有实现逐项比较 | 需明确两包的交付边界，避免形成无独立用途的过渡结果接口 | 待澄清 |
| 随 SPEC-0016 确定统计输入和输出边界后，统一落实数值修改 | 可直接围绕最终数据流定义计算与测试 | 需先明确样本如何传入、未定义值如何传至文件，以及验证入口 | 待澄清 |

需要明确：统计计算器接收什么数据、各指标实际样本数由何处提供、耗时转换在哪里保留 null，以及测试如何调用真实计算路径。统计容器的可见性、引用或值语义和具体类型由两包技术方案共同确定。

## 目标职责模型

| 概念或行为 | 当前所属 | 目标职责 |
| --- | --- | --- |
| 样本筛选及实际样本数 | 计算器从完整 run 集合提取成功样本 | 由 SPEC-0016 明确筛选和数据交接；本包按各指标的实际样本数应用数值规则 |
| 数值统计及耗时转换 | Experiments 统计计算器 | 仍由 Experiments 负责单样本未定义、Infinity 分类、稳定计算与耗时精度 |
| 未定义值呈现 | 内存统计结果 | 内部保留 null，文件输出为空字段；与 SPEC-0016 确定传递边界 |
| 结果持有和文件生命周期 | Runner 和公开结果集合 | 由 SPEC-0016 负责；本包不另设一套所有权协议 |

## 信任和验证设计

| 输入或结果 | 验证责任 | 需要保证的行为 |
| --- | --- | --- |
| 各指标样本数 | 统计输入与计算边界，具体交接待澄清 | 目标样本数可与成功 run 数不同，单样本规则按当前指标应用 |
| Infinity 与有限样本 | Experiments 数值计算 | 未定义为 null；保留显式分类、缩放及补偿求和，不能先产生 NaN 再转换 |
| 耗时标准差 | 耗时转换边界，具体实现待澄清 | null 不进入非空转换，有定义时保留当前 tick 精度与舍入规则 |
| 文件缺失值 | SPEC-0016 的格式化边界 | null 留空，有限零值仍为零，不从已舍入文本反算统计 |

这些检查属于 Case 汇总，不进入 Core 或算法的逐候选热路径。测试入口需覆盖正式计算路径，其可访问方式在 Plan 中确定。

## API 与行为变化

- 数值目标：单样本标准差为 null；均值、中位数、极值保留适用的单样本值；空样本和多样本规则按 Spec 执行。
- 耗时目标：标准差在内部计算、耗时转换和输出之间保持可空；CSV 区别空字段与数值零。
- 公共结果入口、统计容器的呈现及调用方迁移由 SPEC-0016 协调，本计划尚未选定具体容器类型或可见性。
- 两包技术方案需共同明确计算输入、转换位置与文件输出的数据契约，之后才能确定具体签名和文件修改范围。

## 替代与清理计划

- 替代单样本标准差返回零及强制耗时标准差有值的行为；保留有定义的多样本数值规则。
- 核对现有单样本断言、DurationStatistics 注释及所有耗时转换消费者，具体改写清单在技术方案确定后落实。
- 数值测试需使用确定样本，集成测试需验证最终文件中的实际样本数和缺失值；测试组织及可访问方式待澄清，不预设测试包装。
- 结果层清理由 SPEC-0016 统一负责；本包核对 StandardDeviation、单样本、single sample 和 RequireDefined 的引用。

## 连带影响矩阵

| 区域 | 是否受影响 | 具体影响或无影响理由 | 预期验证 |
| --- | --- | --- | --- |
| Core / Algorithms | 否 | 评估域、单次执行及随机状态不由本包改变 | Release 回归 |
| Experiments | 是 | 单样本判断、nullable 耗时转换及与文件输出的交接 | 数值与文件行为测试 |
| Tests | 是 | 空、单、多样本和确定 ticks；测试入口待方案确定 | 自动化测试 |
| Examples | 是 | 按 SPEC-0016 消费文件时保留空标准差 | 示例执行与读取检查 |
| Benchmarks | 否 | 本包不提出性能优化或加速主张 | 数值实现审查；保存成本归 SPEC-0016 |
| XML 文档 | 是 | 按最终签名说明未定义值及耗时转换语义 | 注释与实现核对 |
| [用户手册](../../guides/user-guide.md) | 是 | “NaN 与 Infinity”和实验统计说明单样本缺失及多相同样本为零 | 读取示例与测试对照 |
| [API Overview](../../api/overview.md) | 是 | 按最终结果呈现同步统计入口导航 | DocFX 引用检查 |
| [开发者手册](../../architecture/developer-guide.md) | 是 | 对齐计算、样本交接和未定义值呈现的职责 | 源码与契约核对 |
| [架构概览](../../architecture/overview.md) | 是 | “数值、随机与 SIMD 现状”在实现后同步单样本语义；所有权由 SPEC-0016 协调 | 现状文档核对 |
| [ENGINEERING](../../../ENGINEERING.md) | 否 | 数值域、单一职责及批准流程继续适用 | 契约审查 |
| Spec / ADR 索引 | 是 | 核对本包与 SPEC-0001、SPEC-0016 的当前分工 | 链接与适用范围核对 |

## 需求—验证设计

| 需求 | 需覆盖的行为 | 测试层级与预期证据 |
| --- | --- | --- |
| FR-001 | 四类指标单样本；目标有限值及正负 Infinity；各指标样本数不同 | 数值与文件集成，入口待技术方案确定；单样本标准差缺失，其余适用统计保留 |
| FR-002 | 耗时单样本缺失、多样本有定义、舍入及空字段与 0.000 | 确定 tick 样本与文件格式检查；不使用墙钟阈值 |
| FR-003 | 空样本、相同有限样本、n - 1 分母、单侧及相反 Infinity、极端有限值 | 数值回归及最终文件检查 |

耗时验证使用确定样本，例如 [10000, 30000] ticks 的样本标准差按当前舍入为 14142 ticks；不能从已格式化为毫秒三位小数的明细反推精确标准差。数值测试与文件集成的具体拆分、访问方式及命令待技术方案确定。

## 平台与能力验证矩阵（涉及平台特定能力或性能时）

本包没有平台特定能力或性能目标。数值验证应记录实际运行环境；文件及平台行为的覆盖由 SPEC-0016 协调，未执行的平台不记为已验证。

## 风险和回退

- 可能的行为漂移：用 Case 成功数替代目标实际样本数，或数值标准差为 null 而耗时转换仍要求有值。
- 及早发现方式：确定样本同时检查数值结果、耗时转换及最终文件字段，具体测试入口待澄清。
- 若需要改变数值域、样本标准差定义或耗时精度，应返回 Spec 澄清；若改变结果生命周期或样本筛选，应与 SPEC-0016 协调。

## ADR 判断

nullable、Infinity 分类和稳定计算沿用 [ADR-0015](../../decisions/0015-ordered-extended-evaluation-values.md) 的数值决策。文件所有权和执行入口由 [ADR-0028](../../decisions/0028-file-owned-experiment-results.md) 及 SPEC-0016 管理。具体技术方案确定后核对是否触及这些决策；当前不新增数值决策。

## 批准记录

- 计划批准：—
- 批准日期：—
