# SPEC-0016 实施任务

## 任务拆分前提

按已批准的 [Plan](./plan.md) 实施。统计首版与 [SPEC-0017](../SPEC-0017-single-sample-standard-deviation/tasks.md#t001统计数值与文件呈现) 一起接入 CSV 汇总。

## T001：文件结果与 Case 统计生命周期

- 状态：`Completed`
- 覆盖需求：`FR-001`、`FR-002`、`FR-003`、`FR-004`、`FR-005`、`FR-006`、`FR-007`、`FR-008`、`FR-010`、`FR-011`、`FR-012`、`NFR-001`
- 依赖：Approved Plan。
- 实施步骤：
  1. 在 `tests/Metaheuristics.Tests/Experiments` 定义文件可见行为，覆盖表头、字段、计划映射、取消、失败和重建。
  2. 更新 `Configuration` 的必需输出设置、Case 条件和上限、Group 区间。以 `CaseState` 和统计计算器接收当前 run 标量，删除旧内存结果。
  3. 实现批次认领与 CSV 写入，再由 `ExperimentRunner` 调度 Group、提交结果和补齐取消尾部。
  4. 迁移示例和现状文档，核对公开 XML 契约。
- 完成条件：对应行为有自动化测试，实际实现与公共契约一致，相关用户/API 文档、架构概览、开发者手册及示例完成现状核对。
- 验证结果：Release 测试覆盖批次和执行行为；已迁移公开 API 文档、手册及示例。

## T002：中断、互操作及成本验证

- 状态：`Completed`
- 覆盖需求：`FR-006`、`FR-009`、`FR-010`、`FR-012`、`NFR-001`
- 依赖：Approved Plan、T001。
- 实施步骤：验证启动前错误和保存异常边界；用外部 CSV/JSON 读取验证完整记录边界、30+70 合并及固定预算结果一致性；以 Release 路径测量短 run 网格和长 run，包含关闭文件的耗时与分配。
- 完成条件：证据能够支撑对应需求，记录实际源码、环境、方法和覆盖限制，结论不超出实测范围。
- 验证结果：通过批次合并、直接求解核对和活动/中断文件读取，完成两种负载的端到端及最终关闭测量，详见 [Verification](./verification.md)。

## T003：审查与整体验收

- 状态：`Completed`
- 覆盖需求：`FR-001`、`FR-002`、`FR-003`、`FR-004`、`FR-005`、`FR-006`、`FR-007`、`FR-008`、`FR-009`、`FR-010`、`FR-011`、`FR-012`、`NFR-001`
- 依赖：Approved Plan、T001、T002。
- 实施步骤：依次做正确性审查和独立的过度防御、结构与可读性审查。处理发现后执行仓库 CI 的 Release restore/build/test、文档验证、DocFX 和格式检查，并执行示例。
- 完成条件：需求、清理、审查处置、验证结果和现状文档处理完整记录于 Verification，完成后再判断 Spec 的实施状态。
- 验证结果：两轮独立代码审查完成，Release 回归 232 项通过。示例、格式和文档验证及作用域内的质量检查通过，处置与观测见 [Verification](./verification.md)。
