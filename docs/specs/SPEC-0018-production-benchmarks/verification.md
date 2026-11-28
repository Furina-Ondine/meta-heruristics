# SPEC-0018 验证报告

- Spec：[生产库性能基准](./spec.md)
- 最终结果：`Passed`

## 需求覆盖

| 需求 | 实现位置 | 测试或基准 | 文档 | 结果 |
| --- | --- | --- | --- | --- |
| FR-001 | `Core/`、`Algorithms/`、`Experiments/` | 三层 Dry 均已实际执行，49 / 288 / 3 个用例 | [生产库基准](../../benchmarks/README.md) | Passed |
| FR-002 | `Program.cs`、`ExperimentBatchBenchmarks`、`PeakMemoryCommand` | 时间、分配各 340 项，两个规模各三个独立峰值样本 | [计量边界](../../benchmarks/README.md#工作负载) | Passed |
| FR-003 | `BenchmarkDimensions`、`AlgorithmWorkloads`、各层工作量校验 | 算法完整矩阵、同 seed 独立重放和两份短批次 CSV 前缀均通过 | [首版工作负载](plan.md#首版工作负载) | Passed |
| FR-004 | Benchmarks 项目引用、分类与入口 | 干净快照发现、筛选和实跑，Release 测试与文档检查通过 | [运行说明](../../benchmarks/README.md#运行) | Passed |

## 源码与环境

- 被测源码 `e6b655b015236060e052f687af2c0891649380fc` 的独立快照。该版本沿用生产库和发布项目的实现，首次建立常设基准数据。
- Windows 11 25H2（10.0.26200.9818），AMD Ryzen 7 9800X3D，8 核 16 线程，x64 RyuJIT，SDK 10.0.400、运行时 10.0.11、BenchmarkDotNet 0.15.8。批次写入 Windows 系统临时目录，所在卷为本机 NTFS。
- BenchmarkDotNet 为各次测量应用高性能电源计划并恢复原计划。实际 worker 的 `Vector<double>.Count`、`Vector<ulong>.Count` 均为 4。Vector128、Vector256、Vector512 硬件加速可用，支持 AVX2、AVX512F、AVX512F.VL 与 FMA，AVX10v1 和 AdvSIMD 不可用。未设置 `DOTNET_MaxVectorTBitWidth`。

## Dry 与工作量

- 干净源码快照的 `--list flat` 输出 15 个方法。三层 Dry 分别实跑 49、288、3 个参数用例，所有 worker 成功退出，报告均有 Mean。发现结果未出现旧候选、参考实现或模拟调度。
- Core 覆盖 4 个单值、24 个 Fill、18 个 Repair、3 个评价比较。实际 Clamp 固定向量宽度为 8。Repair 每次计量调用实跑 1,024 个操作，各长度越界数依次为 3、8、13、25、40、80，RandomReset 校验这些输入的实际随机状态消费。长度 30 的正态 Fill 每次覆盖 3 个完整块和 6 个尾部元素，对应 8 个向量随机源回合。
- Algorithms 核对公开具体优化器注册集合和 288 个不同的方法与参数键。两个工作区入口使用相同 seed 时，迭代、评价和最优评价一致。全矩阵均达 30 次迭代，Cuckoo 每 run 604 次评价，其他算法 1,984 次。每个带约束用例的 64 个初代个体中均出现可行与不可行样本，Firefly 在计量外核对移动和 Repair 次数。
- Experiments 校验独占读取的两张关闭后的 CSV、Case 与重复序号覆盖、seed、Group、位置、统计样本数及成功状态。ShortGrid10、LongPso30、MixedPso 分别校验 10,000、30、8 个 run，分别为 3,230,000、751,500、102,400 次评价。MixedPso 针对同一 Case 定义另用串行执行核对短 0、长 0、短 1、长 1 的计划供给顺序，实际测量的全局并发为 2。

## 命令

从被测提交的干净源码树恢复和编译。

```powershell
dotnet restore Metaheuristics.NET.slnx --property:NuGetAudit=false --disable-build-servers -m:1
dotnet build Metaheuristics.NET.slnx --configuration Release --no-restore --disable-build-servers -m:1
$benchmarkProject = 'benchmarks/Metaheuristics.Benchmarks'
$artifactRoot = [IO.Path]::GetFullPath('.artifacts/benchmarks')
$env:NuGetAudit = 'false'
dotnet run -c Release --no-build --project $benchmarkProject -- --list flat
foreach ($layer in 'Core', 'Algorithms', 'Experiments') {
    dotnet run -c Release --no-build --project $benchmarkProject -- --allCategories $layer --filter '*' --job Dry --artifacts "$artifactRoot/$layer-dry"
}
foreach ($layer in 'Core', 'Experiments', 'Algorithms') {
    dotnet run -c Release --no-build --project $benchmarkProject -- --allCategories $layer --filter '*' --warmupCount 5 --iterationCount 12 --iterationTime 100 --artifacts "$artifactRoot/$layer-time"
    dotnet run -c Release --no-build --project $benchmarkProject -- --allCategories $layer --filter '*' --warmupCount 5 --iterationCount 12 --iterationTime 100 --artifacts "$artifactRoot/$layer-allocation" --memory
}
dotnet run -c Release --no-build --project $benchmarkProject -- --allCategories Core --filter '*RandomFillBenchmarks.FillStandardNormal(Length: 30)' --job Dry --artifacts "$artifactRoot/core-replay"
dotnet run -c Release --no-build --project $benchmarkProject -- --allCategories Algorithms --filter '*OptimizationRunBenchmarks.*(Seed: *, Algorithm: Firefly, Problem: ConstrainedSphere, Dimension: 30)' --job Dry --artifacts "$artifactRoot/algorithms-replay"
foreach ($sample in 1..3) {
    dotnet run -c Release --no-build --project $benchmarkProject -- --peak-memory ShortGrid10
    dotnet run -c Release --no-build --project $benchmarkProject -- --peak-memory ShortGrid100
}
```

正式采样的自动校准迭代目标为 100 ms。Repair 和批次每迭代固定一次基准调用，实际时长取决于工作负载。托管分配取独立诊断运行中的 `Allocated`。

## 首版正式数据

三层的时间和分配报告分别确认 49、288、3 个参数用例，按方法与参数一一匹配。Mean 和 Error 来自独立时间运行，Error 是 99.9% 置信区间的半宽。分配来自相同工作负载的独立诊断运行。全体 340 个用例的指标见[基准数据](evidence/README.md)。

| 层 | 用例 | Mean | Error | 托管分配/操作 |
| --- | --- | ---: | ---: | ---: |
| Core | NextULong | 1.0231 ns | 0.0080 ns | 0 B |
| Core | FillStandardNormal，长度 30 | 86.210 ns | 0.2635 ns | 0 B |
| Core | RandomReset，长度 100，每次 Repair | 768.54 ns | 14.326 ns | 0 B |
| Algorithms | PSO / Sphere，维度 30，seed 20260905，首次 | 84.23 μs | 1.660 μs | 117,732 B |
| Algorithms | 同一 PSO 用例，复用工作区 | 74.87 μs | 0.848 μs | 419 B |
| Experiments | ShortGrid10，每批次 | 37.93 ms | 5.742 ms | 36,191.73 KB |
| Experiments | LongPso30，每批次 | 10.82 ms | 1.629 ms | 437.29 KB |
| Experiments | MixedPso，每批次 | 21.50 ms | 0.352 ms | 423.05 KB |

基准使用共享的逐维均匀初始化器，设置由用例定义确定。历史 SPEC-0016 批次数据使用当时的探针测量，当前结果建立独立基线。

部分耗时用例波动较大。Firefly / Sphere 的首次运行在维度 160、seed 20261128 时，Error 为 18.139 ms，超过 Mean 15.697 ms。报告保留这次实测及误差，后续比较该用例时应重新采样。

### 实际算法配置

以下参数由 Algorithms 计量前输出的实际选项记录取得。Experiments 采用同一 PSO 默认配置，种群按各 Case 设置。

```json
{
  "Bat": {"PopulationSize":64,"VelocityLowerBound":-2,"VelocityUpperBound":2,"FrequencyLowerBound":0,"FrequencyUpperBound":2,"InitialLoudnessLowerBound":0.7,"InitialLoudnessUpperBound":1,"InitialPulseRateLowerBound":0,"InitialPulseRateUpperBound":0.4,"LoudnessDecay":0.98,"PulseRateGrowth":0.98},
  "Cuckoo": {"PopulationSize":64,"AbandonmentRate":0.25,"LevyExponent":1.5,"GaussianScale":1,"BaseLevyScale":10,"AbandonmentPerturbationScale":0.5,"LevyCandidateCount":2,"StepDecayIterations":100},
  "Pso": {"PopulationSize":64,"VelocityLowerBound":-1,"VelocityUpperBound":1,"InitialInertia":0.79,"MinimumInertia":0.4,"InertiaDecay":0.975,"CognitiveCoefficient":2.44,"SocialCoefficient":2.44},
  "Firefly": {"PopulationSize":64,"BaseAttractiveness":0.5,"DistanceAttenuation":12,"InitialRandomStep":0.2,"RandomStepDecay":0.97}
}
```

## 重放与峰值

- 长度 30 的正态 Fill 独立重跑，四次填充的固定种子序列和随机状态续值一致。首值为 `0.3601934826035629`，末值为 `0.541897745161711`，下一回合首 lane 为 `0xC08F323F413D0AE2`。
- 维度 30 的 Firefly / 带约束 Sphere 对两个 seed 分别重跑首次和复用。四个用例的评价数均为 1,984，移动 60,480 次，Repair 60,544 次。按 seed 核对初代可行和不可行数量分别为 21/43、32/32，最优目标值分别为 `363.20096209730582`、`360.26639637395982`，违背量为 0。两种工作区模式的结果一致。
- 在同一 .NET 10.0.11 环境另用生产批次定义运行 ShortGrid10 与 ShortGrid100，全量校验 10,000 和 100,000 条记录。按 `case_id` 和 `repetition_index` 比较 ShortGrid10 与 ShortGrid100 的对应前缀，10,000 条记录的 Group、seed、状态、迭代、评价、目标值和位置一致。
- 峰值在批次 API 返回后读取进程启动以来的峰值工作集。每个样本的两张 CSV 均关闭并通过验证。每个规模的 Case 为同一网格，每次调用分别完成 3,230,000 和 32,300,000 次评价。

| 用例 | 实际 runs/批次 | 三次峰值（字节） | 中位数（字节） | 范围（字节） |
| --- | ---: | --- | ---: | --- |
| ShortGrid10 | 10,000 | 75,845,632 / 76,193,792 / 76,312,576 | 76,193,792 | 75,845,632–76,312,576 |
| ShortGrid100 | 100,000 | 91,525,120 / 91,430,912 / 91,095,040 | 91,430,912 | 91,095,040–91,525,120 |

本次峰值计量覆盖原生 Windows x64。Windows 主机未提供可用 Linux 发行版。

## 工程检查

- 被测源码快照通过 Release restore、build 和 test。构建无警告及错误，测试 232/232 通过。
- `eng/verify-documentation.ps1`、`eng/test-documentation-verifier.ps1`、`dotnet docfx docfx.json --warningsAsErrors` 和 `dotnet format Metaheuristics.NET.slnx --verify-no-changes --no-restore` 均通过。
- 负例检查中，`--peak-memory MixedPso` 显示合法用法并返回 1。将真实批次 CSV 的一条记录状态改为 `Failed` 后，批次校验报告该 Case 的状态不符。算法校验拒绝了错误迭代预算、seed 和不一致的 Firefly 重放。
- 关闭硬件内建后实跑全部 18 个 Repair 用例。诊断进程探测到 Vector128/256/512 均无硬件加速，Clamp 实际宽度为 1，修复结果和随机状态消费均通过检查。
- Crapper 结合全套 Dry 与峰值入口的分支覆盖率。补测标量路径和算法负例后，基准项目的最高 CRAP 为 9.5。Dryer 的唯一候选为两个分别直接调用不同类型生产 Fill 的包装方法，保留独立的调用和返回类型。
- Mutator 在专用副本中对 CSV 评价次数断言的三个变异实跑 ShortGrid10。三个变异均被断言拒绝，无存活或编译无效的变异。
- 本地历史实验副本导致首次 BenchmarkDotNet 项目搜索命中多个同名文件，返回 1 且实际执行数为 0。正式验收从干净快照完成，运行指南记录了同名项目的影响。

## 现状文档核对

| 文档/章节 | 最终处理 | 更新位置或无需更新的理由 |
| --- | --- | --- |
| [架构概览](../../architecture/overview.md#项目与职责) | 已更新 | Benchmarks 职责改为三个生产层级，依赖图增加实际的 Experiments 引用。 |
| [开发者手册](../../architecture/developer-guide.md#项目边界与验证) | 已更新 | 同步项目依赖并链接基准工程入口。 |
| [生产库基准](../../benchmarks/README.md) | 已更新 | 新增基准入口，说明发现、筛选、独立时间和分配、峰值用例及跨版本测量条件。 |
| [RunGroup 调度报告](../../benchmarks/run-group-scheduling.md)、[本规格](spec.md#问题与动机) | 已更新 | 改用历史源码路径文字，旧命令标明适用版本。旧数据沿用，当前入口指向生产基准。 |
| [ENGINEERING](../../../ENGINEERING.md)、[ADR 索引](../../decisions/README.md)、[ADR-0029](../../decisions/0029-production-benchmark-project-dependencies.md) | 已更新 | 批准时同步工程契约的依赖图，ADR 索引指向 ADR-0029；其决策范围接替 ADR-0003 的 Benchmarks 条款。 |
| [用户手册](../../guides/user-guide.md)、[API Overview](../../api/overview.md)、示例及运行时 XML | 无需更新 | 三个生产项目的公开契约、调用方式及输出格式均与基准重整前一致，现有示例使用同一运行时入口。 |
