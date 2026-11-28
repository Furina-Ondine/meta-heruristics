# SPEC-0017 验证报告

## 元数据

- Spec：[`spec.md`](./spec.md)
- Plan：[`plan.md`](./plan.md)
- Tasks：[`tasks.md`](./tasks.md)
- 验证日期：2026-11-28
- 最终结果：`Passed`

数值测试和文件集成测试已通过。整体工程检查见 [SPEC-0016 验证报告](../SPEC-0016-experiment-csv-results/verification.md)。

## 需求覆盖

| 需求 | 实现位置 | 测试或基准 | 文档 | 结果 |
| --- | --- | --- | --- | --- |
| FR-001 | `CaseState`、`ExperimentStatisticsCalculator` | 单有限值和正负 Infinity；文件集成检查一个可行样本与多个成功样本的不同标准差 | 用户手册特殊值、实验统计 | Passed |
| FR-002 | `CreateDuration`、`CsvFormat.AppendMilliseconds` | 确定的 ticks 检查空字段、`0.000`、`14142` ticks 写为 `1.414` ms | 架构概览数值现状 | Passed |
| FR-003 | `CreateNumeric`、`StandardDeviation` | 空样本、相同值、已知分母、双侧及单侧 Infinity、极端有限值 | 用户手册特殊值 | Passed |

测试入口为 `Metaheuristics.Tests.Experiments` 下的 `ExperimentStatisticsTests` 和 `ExperimentRunnerTests`。

## 数值变异检查

对隔离副本中的样本标准差分母表达式执行 Mutator。单 worker 运行，隔离基线的 209 项测试通过。对 `/` 改为 `*`、`-` 改为 `+`、`1` 改为 `0` 的三个变异，现有测试全部检出。当前完整工作区的 Release 回归另有 232 项测试通过。

下列命令中的行号来自当时的隔离副本。当前源码应定位到 `StandardDeviation` 中的 `sortedValues.Count - 1`。

```powershell
mutator.ps1 --use-existing-coverage --lines 177 --max-workers 1 `
    --test-command '$env:UseSharedCompilation="false"; $env:MSBUILDDISABLENODEREUSE="1"; dotnet build tests/Metaheuristics.Tests/Metaheuristics.Tests.csproj --configuration Release --no-restore -m:1; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }; dotnet test tests/Metaheuristics.Tests/Metaheuristics.Tests.csproj --configuration Release --no-build' `
    src/Metaheuristics.Experiments/Results/ExperimentStatistics.cs
```

## 现状文档核对

| 文档/章节 | 最终处理 | 更新位置或无需更新的理由 |
| --- | --- | --- |
| [架构概览](../../architecture/overview.md) | 已更新 | 数值现状说明单样本标准差以空字段输出。 |
| [用户手册](../../guides/user-guide.md) | 已更新 | “理解 NaN 与 Infinity”区分空标准差与相同有限样本的零标准差；重复实验章节说明各指标的样本口径。 |
| [开发者手册](../../architecture/developer-guide.md) | 已更新 | “结果、失败与取消”记录样本交接及未定义值的呈现。 |
| [API Overview](../../api/overview.md)、[示例](../../../examples/Metaheuristics.ExperimentTutorial/Program.cs) | 已更新 | 由文件提供统计，读取时保留缺失；已删除内存统计类型的 API 导航。 |
| [README](../../../README.md) | 无需更新 | 统计细节归用户手册，README 的批次入口已按 SPEC-0016 更新。 |
| [ENGINEERING](../../../ENGINEERING.md) | 无需更新 | 目标和约束数值域、责任边界、扩展实数规则继续适用。 |
| [SPEC-0001](../SPEC-0001-evaluation-special-values/spec.md) | 无需更新 | 已批准的适用范围已将单样本规则指向本包。 |
| [ADR-0015](../../decisions/0015-ordered-extended-evaluation-values.md) | 已更新 | 状态区链接当前样本筛选、CSV 呈现和单样本标准差规则。历史决策及仍适用的 Infinity 分类和稳定计算保留。 |
| [当前索引](../README.md) | 已更新 | 同步本包验收状态并保留特殊数值规则入口。 |

## 未解决问题

历史 Mutator 结果依赖本地隔离副本与覆盖率输入，尚缺可独立重建这次变异运行的归档。数值契约仍由当前仓库的自动化测试覆盖。
