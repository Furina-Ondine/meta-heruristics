# SPEC-0017 验证报告

## 元数据

- Spec：[`spec.md`](./spec.md)
- Plan：[`plan.md`](./plan.md)
- Tasks：[`tasks.md`](./tasks.md)
- 验证日期：2026-11-05
- 最终结果：`Pending`
- Approved Spec 基线：`87cb931b67aac1df720fc670c63d966fb9ca2880`
- Approved Plan：`f6f69b341934a7beb1fcc4dfbbd001d1363f1c98`

## 需求覆盖

实现见 [ExperimentStatisticsCalculator](../../../src/Metaheuristics.Experiments/Results/ExperimentStatistics.cs)，确定标量测试见 [ExperimentStatisticsTests](../../../tests/Metaheuristics.Tests/Experiments/ExperimentStatisticsTests.cs)，文件集成见 [ExperimentRunnerTests](../../../tests/Metaheuristics.Tests/Experiments/ExperimentRunnerTests.cs)。

| 需求 | 实现位置 | 测试或基准 | 文档 | 结果 |
| --- | --- | --- | --- | --- |
| FR-001 | StandardDeviation、各指标实际样本数 | 四类单样本 null；有限值/正负 Infinity；不同指标样本数；CSV 缺失 | 用户手册统计；内部统计注释 | Pending |
| FR-002 | DurationStatistics、CreateDuration | [10000,30000] ticks →14142 ticks→1.414；[0,1] 舍入；null 与 0.000 | SPEC-0017 Plan；用户手册毫秒精度 | Pending |
| FR-003 | 缩放、补偿求和、排序、Infinity 分类 | 空样本、n-1、相同有限样本零、单侧/相反 Infinity、double.MaxValue | 架构数值；SPEC-0001 当前适用范围 | Pending |

筛选、文件流程及生命周期的整体验收见 [SPEC-0016 Verification](../SPEC-0016-experiment-csv-results/verification.md)。耗时数值测试使用确定 ticks，没有从已舍入明细反算内部标准差或使用墙钟速度阈值。

## 工程验证与两轮审查

最终 Release 构建、测试、格式、文档及教程结果与 SPEC-0016 共同记录。普通 review 已核对 nullable 转换、实际样本数及数值算法；后续专项 review 确认这些数值分支服务现有契约，未建议新增重构。

## 现状文档核对

| 文档/章节 | 最终处理 | 更新位置或无需更新的理由 |
| --- | --- | --- |
| [架构概览](../../architecture/overview.md) | 已更新 | 数值、随机与 SIMD 现状保留 nullable 原则并链接本包；数据流和所有权按 SPEC-0016 同步。 |
| [用户手册](../../guides/user-guide.md) | 已更新 | 按各指标实际样本数解释统计，区别单样本空标准差与多相同有限样本的零；读取示例保留缺失。 |
| [开发者手册](../../architecture/developer-guide.md) | 已更新 | 统计仍由 Experiments 负责，结果生命周期归 SPEC-0016；单样本数值规则链接本包。 |
| [API Overview](../../api/overview.md) | 已更新 | 不再引用内收统计类型，保留有效执行入口和数值主题导航。 |
| [README](../../../README.md) | 无需更新 | 文件消费摘要由 SPEC-0016 同步，数值定义集中在本规格和源码，无需在首页重复。 |
| [ENGINEERING](../../../ENGINEERING.md) | 无需更新 | nullable 表达未定义量、扩展实数域、数值验证和职责边界继续适用，无新增工程规则。 |
| [SPEC-0001](../SPEC-0001-evaluation-special-values/spec.md)、[ADR-0015](../../decisions/0015-ordered-extended-evaluation-values.md)、[当前索引](../README.md) | 已更新 | 单样本零标准差条款明确指向本包，其余扩展实数计算仍有效；结果呈现迁移直接指向 SPEC-0016。 |

## 未解决问题

最终工程验证与文件集成复测尚在执行；完成前不宣告验收通过。
