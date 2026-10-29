---
uid: api-overview
---

# API Overview

本页只提供能力和入口地图。生成网页后，下面的类型名称通过 `xref:` 链接跳转到成员级 API Reference；Markdown 源文件无法直接解析这些链接。请先按本页末尾的“生成 API Reference”说明构建并打开网页。第一次使用请从[用户使用手册](../guides/user-guide.md)开始。

## 定义优化问题

```text
ContinuousProblem
├─ IObjectiveFunction       必需：评价候选位置
├─ IConstraint             可选：报告非负约束违背量
└─ ICandidateRepair        可选：修复候选位置，默认 Clamp [0, 10]
```

主要入口：

- [ContinuousProblem](xref:Anastasya.Metaheuristics.Core.Problems.ContinuousProblem)
- [IObjectiveFunction](xref:Anastasya.Metaheuristics.Core.Problems.IObjectiveFunction)
- [IConstraint](xref:Anastasya.Metaheuristics.Core.Problems.IConstraint)
- [CandidateRepairs](xref:Anastasya.Metaheuristics.Core.Problems.CandidateRepairs)

## 执行一次优化

```text
Problem + Optimizer + OptimizationRunOptions
    → OptimizationRunner.Execute
    → OptimizationRunSummary + Optimizer.BestPosition
```

主要入口：

- [OptimizationRunner](xref:Anastasya.Metaheuristics.Core.Execution.OptimizationRunner)
- [OptimizationRunOptions](xref:Anastasya.Metaheuristics.Core.Execution.OptimizationRunOptions)
- [StoppingConditions](xref:Anastasya.Metaheuristics.Core.Execution.StoppingConditions)
- [BatOptimizer](xref:Anastasya.Metaheuristics.Algorithms.Bat.BatOptimizer)
- [BatOptimizerOptions](xref:Anastasya.Metaheuristics.Algorithms.Bat.BatOptimizerOptions)
- [PsoOptimizer](xref:Anastasya.Metaheuristics.Algorithms.Pso.PsoOptimizer)
- [PsoOptimizerOptions](xref:Anastasya.Metaheuristics.Algorithms.Pso.PsoOptimizerOptions)
- [FireflyOptimizer](xref:Anastasya.Metaheuristics.Algorithms.Firefly.FireflyOptimizer)
- [FireflyOptimizerOptions](xref:Anastasya.Metaheuristics.Algorithms.Firefly.FireflyOptimizerOptions)
- [CuckooOptimizer](xref:Anastasya.Metaheuristics.Algorithms.Cuckoo.CuckooOptimizer)
- [CuckooOptimizerOptions](xref:Anastasya.Metaheuristics.Algorithms.Cuckoo.CuckooOptimizerOptions)

每次运行的随机状态由 `OptimizationRunContext` 按 `ulong` seed 创建并拥有。扩展策略从 `context.Random` 获取封闭的 `RandomSource`；调用方不能自行构造、替换或带出该随机源。批量填充入口和标准正态采样见：

- [RandomSource](xref:Anastasya.Metaheuristics.Core.Randomness.RandomSource)
- [StandardNormal](xref:Anastasya.Metaheuristics.Core.Randomness.StandardNormal)
- [OptimizationRunContext.Random](xref:Anastasya.Metaheuristics.Core.Execution.OptimizationRunContext.Random)

## 运行重复实验

```text
ExperimentCase + ExperimentDefinition + ExperimentExecutionOptions
    → ExperimentRunner.RunAsync
    → ExperimentResult
```

主要入口：

- [ExperimentCase&lt;TConfiguration&gt;](xref:Anastasya.Metaheuristics.Experiments.Configuration.ExperimentCase`1)
- [ExperimentCase](xref:Anastasya.Metaheuristics.Experiments.Configuration.ExperimentCase)
- [ExperimentDefinition](xref:Anastasya.Metaheuristics.Experiments.Configuration.ExperimentDefinition)
- [ExperimentExecutionOptions](xref:Anastasya.Metaheuristics.Experiments.Configuration.ExperimentExecutionOptions)
- [ExperimentGroupFactory&lt;TConfiguration&gt;](xref:Anastasya.Metaheuristics.Experiments.Configuration.ExperimentGroupFactory`1)
- [ExperimentGroupContext](xref:Anastasya.Metaheuristics.Experiments.Configuration.ExperimentGroupContext)
- [ExperimentGroupSetup](xref:Anastasya.Metaheuristics.Experiments.Configuration.ExperimentGroupSetup)
- [ExperimentRunner](xref:Anastasya.Metaheuristics.Experiments.Execution.ExperimentRunner)
- [ExperimentResult](xref:Anastasya.Metaheuristics.Experiments.Results.ExperimentResult)
- [ExperimentCaseResult](xref:Anastasya.Metaheuristics.Experiments.Results.ExperimentCaseResult)
- [ExperimentRunResult](xref:Anastasya.Metaheuristics.Experiments.Results.ExperimentRunResult)
- [ExperimentExecutionStatus](xref:Anastasya.Metaheuristics.Experiments.Results.ExperimentExecutionStatus)
- [BestPositionMatrix](xref:Anastasya.Metaheuristics.Experiments.Results.BestPositionMatrix)
- [ExperimentStatistics](xref:Anastasya.Metaheuristics.Experiments.Results.ExperimentStatistics)
- [ExperimentRunCounts](xref:Anastasya.Metaheuristics.Experiments.Results.ExperimentRunCounts)
- [NumericStatistics](xref:Anastasya.Metaheuristics.Experiments.Results.NumericStatistics)
- [DurationStatistics](xref:Anastasya.Metaheuristics.Experiments.Results.DurationStatistics)

按任务学习配置、参数网格、算法与场景比较，见[Experiments 教程](../guides/user-guide.md#使用-experiments-组织重复实验)；沿模块、工厂和调度调用链阅读实现，见[开发者手册的 Experiments 章节](../architecture/developer-guide.md#接入-experiments)。当前这些入口返回内存结果，库尚未提供实验结果文件保存或归档读取入口。

## 实现自己的策略

| 目的 | 扩展接口 |
| --- | --- |
| 定义目标函数 | [IObjectiveFunction](xref:Anastasya.Metaheuristics.Core.Problems.IObjectiveFunction) |
| 定义约束 | [IConstraint](xref:Anastasya.Metaheuristics.Core.Problems.IConstraint) |
| 生成初始候选 | [ICandidateInitializer](xref:Anastasya.Metaheuristics.Core.Problems.ICandidateInitializer) |
| 修复候选位置 | [ICandidateRepair](xref:Anastasya.Metaheuristics.Core.Problems.ICandidateRepair) |
| 定义停止规则 | [IStoppingCondition](xref:Anastasya.Metaheuristics.Core.Execution.IStoppingCondition) |
| 实现完整算法 | [IOptimizer](xref:Anastasya.Metaheuristics.Core.Execution.IOptimizer) |

实现契约、状态所有权、随机性和验证要求见[开发者架构手册](../architecture/developer-guide.md)。

## 生成 API Reference

API Reference 不是仓库中的手写页面，而是由 DocFX 根据运行时程序集签名和源码 XML 注释生成的本地产物。Markdown 源文件中的 `xref:` 链接只有在生成的网站中才能解析；请从仓库根目录执行：

```powershell
dotnet tool restore
dotnet docfx docfx.json --warningsAsErrors
```

构建成功后，从仓库根目录启动本地预览：

```powershell
dotnet docfx serve docs/reference/_site --hostname 127.0.0.1 --port 8080
```

在浏览器中打开 [API Overview](http://127.0.0.1:8080/docs/api/overview.html) 或 [Experiments 教程](http://127.0.0.1:8080/docs/guides/user-guide.html#使用-experiments-组织重复实验)。类型链接会跳转到生成的成员级 API Reference，教程中的代码包含也会展开为完整片段。预览服务器只监听本机，结束阅读后在终端按 `Ctrl+C` 停止；如果改用其他端口，地址也要相应调整。

`docs/reference/api`（DocFX 元数据）和 `docs/reference/_site`（静态网站）均为本地生成目录，不提交到 Git；删除后可按上述步骤重新生成。
