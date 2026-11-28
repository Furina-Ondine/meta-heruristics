# SPEC-0018：生产库性能基准

## 元数据

- 编号：`SPEC-0018`
- 状态：`Approved`
- 当前适用性：`Current`
- 创建日期：2026-11-28
- 批准人：项目作者
- 批准日期：2026-11-28
- 替代：无
- 被替代：无
- 相关 ADR：[ADR-0025](../../decisions/0025-direct-tensor-primitives-and-benchmark-execution.md)、[ADR-0029](../../decisions/0029-production-benchmark-project-dependencies.md)

## 当前适用范围

本规格定义仓库常设基准的三层测量、用例维护和首版验收范围。长期工程规则见 [ENGINEERING 的生产库基准](../../../ENGINEERING.md#生产库基准)。

## 问题与动机

现有 Benchmark 入口同时发现生产用例、旧实现副本与候选对照。仓库已有经真实优化器测量的[完整 run 用例](../../../benchmarks/Metaheuristics.Benchmarks/RandomMigrationBenchmarks.cs)。[旧 RunGroup 调度基准](../../benchmarks/run-group-scheduling.md)测量的是模拟工作负载，[SPEC-0016 的批次验证](../SPEC-0016-experiment-csv-results/verification.md#代表性批次成本)通过仓库外探针测过现行批次。维护者还缺一个统一入口，可在有代表性的负载与环境下反复测量库的时间和空间成本。

## 目标

- 提供 Core、Algorithms、Experiments 三层生产基准，各层均有可维护的测量实现和用例集。
- 支持从仓库重放一次测量所用的输入及配置，在相同条件下比较源码修订。
- 测量基础操作、优化 run 和批次的耗时及托管分配，并观察批次规模变化下的峰值内存。

## 架构契合与职责

Benchmarks 负责用例定义、负载组装、测量和结果报告。Core、Algorithms 和 Experiments 按各自的现有契约执行。本规格采用 [ADR-0029](../../decisions/0029-production-benchmark-project-dependencies.md) 批准的 Benchmarks 到 Core、Algorithms 和 Experiments 的单向依赖。

## 功能需求

### FR-001：三层生产基准

- Core 直接测量现行基础操作。首版包括随机单值采样及批量填充、Clamp/Reflect/RandomReset Repair，以及评价比较。批量采样覆盖整向量和带尾部的输入长度，Repair 使用固定比例的越界输入，评价比较覆盖双方可行及可行与不可行的组合。用例在需要时恢复被测操作会修改的状态。
- Algorithms 通过 [`OptimizationRunner.Execute`](../../../src/Metaheuristics.Core/Execution/OptimizationRunner.cs) 运行真实优化器，计量完整的 run。首版算法集为 Bat、Cuckoo、PSO 和 Firefly，问题集为 Sphere、带约束的 Sphere 和 Rastrigin。每个算法与每个问题组合，覆盖首次创建和顺序复用工作区，说明各自的计量边界。Sphere 提供廉价目标，带约束的 Sphere 覆盖约束评价与比较，Rastrigin 在逐维目标计算中引入余弦运算。
- Experiments 通过 [`ExperimentRunner.RunAsync`](../../../src/Metaheuristics.Experiments/Execution/ExperimentRunner.cs) 测完整批次，计入该负载启用的统计、实际 CSV 写入及关闭。首版包含多短 run、以长 run 为主及长短交错三种批次。交错批次在同一次执行中交错提交短、长两类 RunGroup，由同一个有界调度器执行并共享一套批次输出。验收核对 Group 计划的交错和两类 run 的实际工作量、完成状态及文件收尾。
- 验收时逐层实际运行用例，核对生产入口和计量边界。

### FR-002：时间与空间测量

- 三层均可按层和用例运行时间或空间测量。时间报告耗时，空间报告托管分配量。结果标明一次操作、一次 run 或一个批次的计量单位。时间与空间可独立测量并复用同一用例定义。
- Experiments 提供批次规模的峰值用例。固定 Case、单次 run 配置、并发度和输出配置，用相同 seed 序列的对应前缀执行至少两个重复次数。逐规模报告批次的进程峰值驻留内存及计量范围。
- 验收时验证三层可分别得到时间和空间结果，并核对峰值用例的重复次数、实际 run 数和批次文件收尾。

### FR-003：代表性与可复跑的用例集

- 用例有可引用的标识，能查到测量目的、输入规模、必要参数与工作量。常设随机用例使用预先确定的问题实例和 seed。专项验证可抽取其他实例与 seed，在对照前固定实际清单供两版共用。
- Algorithms 独立维护算法集和问题集，完整基准覆盖两者的全部组合。算法集覆盖 `Metaheuristics.Algorithms` 中所有公开、具体的内置 `IOptimizer` 实现；新增内置算法时，同次变更将它加入完整矩阵，并实跑它与现有问题集的全部组合。新增常设问题时，同样核对它与全部内置算法的组合。验收自动核对生产算法集合与基准算法集合一致，并核对完整矩阵的组合覆盖。按需筛选用于指定用例的局部测量，完整基线按完整矩阵运行。
- 测量算法 run 时核对实际迭代与评价次数，其他工作量在影响结论时核对。测量批次时核对实际完成的 run 数及输出。
- 验收时重放记录的随机用例，核对问题实例、seed、运行设置与工作量。首版实测建立基线。

### FR-004：常设运行入口

- 维护者从干净检出能按仓库文档发现和运行三层生产基准，并在不同受支持环境复用用例定义。结果可追溯到用例、源码修订、命令及实际运行环境。
- 现有旧实现副本、候选对照和模拟调度用例退出常设基准项目。
- 验收时按文档执行，并核对常设入口发现的用例和结果记录。

## 非功能需求

首版建立性能基线。具体优化的性能门槛由对应变更定义。

## 验收与现状文档

按上述需求核对三层实测、时间与空间的计量口径、用例重放及常设入口。

验收时核对项目依赖图、架构概览、开发者手册和 ADR 的有效范围，并检查对外的基准使用说明与实际入口相符。

## 批准记录

- 2026-11-28，项目作者批准原三层范围及首版用例。原稿内容 SHA-256 为 `a5edbb55edf7e0a0d41f8e9600f35342175b12b4f5da165f0b3b7bc901b9fc02`。
- 根据后续反馈，Algorithms 改为所有算法与所有问题的组合，Experiments 增加长短交错批次。
- 规格批准：项目作者在会话中批准本次修订。
- 批准日期：2026-11-28
