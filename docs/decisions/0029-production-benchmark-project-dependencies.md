# ADR-0029: 生产库基准的项目依赖

## 状态

Accepted

2026-11-28，项目作者在会话中批准本决策及 [SPEC-0018 技术计划](../specs/SPEC-0018-production-benchmarks/plan.md)。本决策局部接替 [ADR-0003](0003-project-and-package-boundaries.md) 中 Benchmarks 的职责及允许依赖。Core、Algorithms、Experiments、Examples 和 Tests 的职责及依赖继续由 ADR-0003 的现行条款规定。

## 背景

三层常设基准需要在同一个开发者入口测量基础操作、完整优化 run 和完整实验批次。完整批次测量需要调用 Experiments 的生产入口，覆盖实际调度、统计、CSV 写入和关闭。

## 决策

- `Metaheuristics.Benchmarks` 使用单向项目引用连接 Core、Algorithms 和 Experiments。它负责组装用例、运行三层生产基准和报告测量结果，继续随 solution 构建。
- Algorithms 与 Experiments 分别只依赖 Core。需要同时使用两者的基准在 Benchmarks 内组装受测工作负载。

## 替代方案

独立的 Experiments 基准项目可以隔离构建，但会增加开发者入口和工程维护成本。模拟调度可以测量局部机制，但无法覆盖真实批次的统计和文件生命周期。

## 后果

三层共用同一个基准入口和工具链。构建基准也会构建 Experiments。依赖的允许方向见 [ENGINEERING](../../ENGINEERING.md#项目边界)，实际项目引用见[架构概览](../architecture/overview.md#项目与职责)。

## 重新评估条件

当基准工具链或运行环境需要独立交付时，重新评估项目拆分。
