# SPEC-0017 技术计划

## 元数据

- 状态：`Approved`
- 对应 Spec：[`spec.md`](./spec.md)
- Spec 基线提交：`bba7d0110fda0cc3fe5ef33bdfd1e0fb305cdc87`
- 当前实现调查基线：`f6f69b341934a7beb1fcc4dfbbd001d1363f1c98`
- 覆盖需求：`FR-001`、`FR-002`、`FR-003`
- 批准人：项目作者
- 批准日期：2026-11-27

## 当前实现调查

- [ExperimentStatistics.cs](../../../src/Metaheuristics.Experiments/Results/ExperimentStatistics.cs) 包含公开统计容器和内部 ExperimentStatisticsCalculator。Create 接收完整的 ExperimentRunResult 集合，筛选全部成功 run，再从各 run 的 Summary 提取目标值、迭代数、评价次数和耗时；目前目标值没有按最终可行性筛选。
- NumericStatistics.StandardDeviation 使用 double?，但单样本分支返回零。DurationStatistics.StandardDeviation 及构造参数使用非空 TimeSpan，CreateDuration 经 RequireDefined 强制取得数值标准差后转换为耗时。
- CreateNumeric 对样本排序；均值和标准差使用缩放及补偿求和，Infinity 显式分类。FromTicks 以 MidpointRounding.AwayFromZero 舍入到 tick。无成功 run 时，Case 各项指标统计为 null。
- [ExperimentRunner](../../../src/Metaheuristics.Experiments/Execution/ExperimentRunner.cs) 返回完整实验结果；[ExperimentResults.cs](../../../src/Metaheuristics.Experiments/Results/ExperimentResults.cs) 保存 run、Case 和批次结果。[ExperimentRunnerTests](../../../tests/Metaheuristics.Tests/Experiments/ExperimentRunnerTests.cs) 通过返回对象检查有限值、Infinity 和基本样本统计。
- 当前没有 CSV 输出模块、文件集成测试或独立的标量统计测试入口。[实验教程](../../../examples/Metaheuristics.ExperimentTutorial/Program.cs) 消费内存结果。
- 当前单样本标准差为零，耗时转换无法保留未定义值。样本及输出的交接由 [SPEC-0016 Plan](../SPEC-0016-experiment-csv-results/plan.md) 定义。

## 统计输入与计算方案

计算器接收 [SPEC-0016 Case 状态](../SPEC-0016-experiment-csv-results/plan.md#case-数据收集与统计)为所选数值列准备的 `List<double>`，按当前指标实际样本数计算。耗时样本为 ticks。

Case 完成全部明细提交后，计算器对所需样本沿用原地排序及稳定遍历次序，求取所选统计量及必要的中间量。例如计算所选标准差时，保留现有均值、Infinity 分类、有限值缩放和补偿求和规则；均值列由选择独立控制。计算以该指标的实际样本数为准，无论样本数列是否输出。

空列表直接产生缺失统计；非空样本保留适用的极值、均值和中位数。数值统计中的标准差使用 `double?` 表示，先判断 `Count == 1` 并返回 `null`，再按既有 Infinity 及有限多样本规则计算。耗时先按 ticks 完成数值统计；有定义的值按原 `MidpointRounding.AwayFromZero` 转换为 `TimeSpan`，标准差缺失时直接保留 `TimeSpan?` 的 `null`，不进入 `RequireDefined`。

计算器返回内部统计值供本次汇总使用。CSV 按 SPEC-0016 的格式输出，`null` 写空字段，有定义的耗时标准差以毫秒保留三位小数。

## 目标职责模型

| 概念或行为 | 当前所属 | 目标职责 |
| --- | --- | --- |
| 样本筛选及实际样本数 | 计算器从完整 run 集合提取成功样本 | SPEC-0016 提供所需的标量样本和实际样本数；本包按实际样本数应用数值规则 |
| 数值统计及耗时转换 | Experiments 统计计算器 | 仍由 Experiments 负责单样本未定义、Infinity 分类、稳定计算与耗时精度 |
| 未定义值呈现 | 内存统计结果 | 内部统计值保留 null，汇总 CSV 格式化为空字段 |
| 结果持有和文件生命周期 | Runner 和公开结果集合 | 由 SPEC-0016 负责；本包不另设一套所有权协议 |

## 信任和验证设计

| 输入或结果 | 验证责任 | 需要保证的行为 |
| --- | --- | --- |
| 各指标样本数 | 成功且可行计数或成功计数 | 目标样本数可与成功 run 数不同，单样本规则按当前指标应用，与样本数列的选择独立 |
| Infinity 与有限样本 | Experiments 数值计算 | 未定义为 null；保留显式分类、缩放及补偿求和，不能先产生 NaN 再转换 |
| 耗时标准差 | ticks 数值统计到 TimeSpan? 的转换边界 | null 不进入非空转换，有定义时保留当前 tick 精度与舍入规则 |
| 文件缺失值 | SPEC-0016 的格式化边界 | null 留空，有限零值仍为零，不从已舍入文本反算统计 |

## API 与行为变化

公共结果入口和调用方迁移由 SPEC-0016 负责。调用方从汇总文件读取标准差，空字段表示未定义。

## 替代与清理计划

- 替代单样本标准差返回零及强制耗时标准差有值的行为；保留有定义的多样本数值规则。
- 结果层清理由 SPEC-0016 统一负责；本包核对 StandardDeviation、单样本、single sample 和 RequireDefined 的引用。

## 连带影响矩阵

| 区域 | 是否受影响 | 具体影响或无影响理由 | 预期验证 |
| --- | --- | --- | --- |
| Core / Algorithms | 否 | 评估域、单次执行及随机状态不由本包改变 | Release 回归 |
| Experiments | 是 | 单样本判断、nullable 耗时转换及与文件输出的交接 | 数值与文件行为测试 |
| Tests | 是 | 用确定样本验证计算和 CSV 空字段 | 自动化测试 |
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
| FR-001 | 四类指标的单样本、目标有限值及正负 Infinity、目标样本数与其他指标不同 | 正式计算入口及文件集成；单样本标准差缺失，其余适用统计保留 |
| FR-002 | 耗时单样本缺失、多样本有定义、舍入及空字段与 0.000 | 确定 tick 样本与文件格式检查；不使用墙钟阈值 |
| FR-003 | 空样本、相同有限样本、n - 1 分母、单侧及相反 Infinity、极端有限值 | 数值回归及最终文件检查 |

耗时验证使用确定样本。例如 `[10000, 30000]` ticks 的样本标准差舍入为 `14142` ticks，CSV 写作 `1.414` ms。数值测试直接断言舍入后的 ticks，文件集成测试断言字段文本。

## 平台与能力验证矩阵（涉及平台特定能力或性能时）

本包没有平台特定能力或性能目标。数值验证应记录实际运行环境；文件及平台行为的覆盖由 SPEC-0016 协调，未执行的平台不记为已验证。

## 风险和回退

- 可能的行为漂移：用 Case 成功数替代目标实际样本数，或数值标准差为 null 而耗时转换仍要求有值。
- 用目标样本数少于成功 run 数的 Case 核对最终文件字段，用确定的 ticks 样本检查耗时转换。
- 若需要改变数值域、样本标准差定义或耗时精度，应返回 Spec 澄清；若改变结果生命周期或样本筛选，应与 SPEC-0016 协调。

## ADR 判断

nullable、Infinity 分类和稳定计算沿用 [ADR-0015](../../decisions/0015-ordered-extended-evaluation-values.md) 的数值决策。文件所有权和执行入口遵循 [ADR-0028](../../decisions/0028-file-owned-experiment-results.md) 与 SPEC-0016。
