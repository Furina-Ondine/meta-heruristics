# 生产库基准

`Metaheuristics.Benchmarks` 用真实 Core 操作、内置优化器和实验批次测量生产库成本。工作负载和计量边界由 [SPEC-0018 的技术计划](../specs/SPEC-0018-production-benchmarks/plan.md)定义。

## 运行

从仓库根目录使用 `global.json` 指定的 SDK。以下以 Core 为例，其他层将分类改为 `Algorithms` 或 `Experiments`。

```powershell
dotnet restore Metaheuristics.NET.slnx --property:NuGetAudit=false
dotnet build Metaheuristics.NET.slnx --configuration Release --no-restore
$benchmarkProject = 'benchmarks/Metaheuristics.Benchmarks'
$artifactRoot = [IO.Path]::GetFullPath('.artifacts/benchmarks')
dotnet run -c Release --no-build --project $benchmarkProject -- --list flat
dotnet run -c Release --no-build --project $benchmarkProject -- --allCategories Core --filter '*' --job Dry --artifacts "$artifactRoot/core-dry"
dotnet run -c Release --no-build --project $benchmarkProject -- --allCategories Core --filter '*' --warmupCount 5 --iterationCount 12 --artifacts "$artifactRoot/core-time"
dotnet run -c Release --no-build --project $benchmarkProject -- --allCategories Core --filter '*' --memory --warmupCount 5 --iterationCount 12 --artifacts "$artifactRoot/core-allocation"
```

BenchmarkDotNet 会在 solution 目录内搜索基准项目。需要保留同名项目的源码副本时，将副本放在当前检出之外。`--list flat` 列出方法，用例身份由方法与参数共同确定。可将 `--filter '*'` 换成用例过滤串，例如 `'*OptimizationRunBenchmarks.FirstRun*'`。核对报告中实际执行的参数与有效结果。时间取普通运行，`--memory` 报告每次操作的托管分配，含异步批次工作线程在测量窗口内的分配。

## 工作负载

| 层 | 用例与单位 |
| --- | --- |
| Core | 一次随机采样、批量 Fill、Repair 或评价比较。批量和 Repair 使用长度 10、30、50、100、160、320。Repair 每次调用修复 1,024 个预先重置的输入，结果按一次 Repair 报告。 |
| Algorithms | 完整优化 run。所有内置优化器与 Sphere、带约束的 Sphere、Rastrigin 全组合。使用与 Core 相同的六档维度、两个固定 seed、64 个个体和 30 次迭代。首次 run 计入优化器创建。复用 run 事先准备同维工作区，测量重置、迭代及取得汇总。 |
| Experiments | 完整批次。短网格 10,000 runs，长批次 30 runs，长短交错批次 8 runs。测量实际调度、统计、CSV 写入和关闭。目录准备、两张 CSV 的完整性校验及清理在测量窗口之外。 |

维护用例时记录实际走到的生产路径、代表性成本和工作量。新增内置优化器或常设问题时，实跑涉及新增项的完整算法与问题组合。比较版本时固定用例、seed、运行环境和测量边界，核对实际评价数或批次工作量。

## 批次峰值内存

```powershell
dotnet run -c Release --no-build --project $benchmarkProject -- --peak-memory ShortGrid10
dotnet run -c Release --no-build --project $benchmarkProject -- --peak-memory ShortGrid100
```

两个规模采用同一 Case 网格、PSO 参数、并发和输出配置，共用 seed 序列前缀。每条命令启动独立进程，运行 10,000 或 100,000 次。输出通过校验的实际 run 数和进程峰值驻留字节。峰值从进程启动统计至批次返回后的读取点，含运行时初始化和用例准备。每个规模用三个独立进程测量并报告中位数和范围。

保存源码修订、完整命令、实际运行时、CPU、ISA 和输出位置类型。向量相关用例以 worker 的能力探测为准。同一环境、参数和测量边界的数据可用于版本对照。首版实测命令及配置见 [SPEC-0018 验证](../specs/SPEC-0018-production-benchmarks/verification.md#命令)。
