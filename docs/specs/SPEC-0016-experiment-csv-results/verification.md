# SPEC-0016 验证报告

## 元数据

- Spec：[`spec.md`](./spec.md)
- Plan：[`plan.md`](./plan.md)
- Tasks：[`tasks.md`](./tasks.md)
- 验证日期：2026-11-05
- 最终结果：`Passed`
- Approved Spec 基线：`87cb931b67aac1df720fc670c63d966fb9ca2880`
- Approved Plan 与所有权决策：`f6f69b341934a7beb1fcc4dfbbd001d1363f1c98`
- 实现与验证源码：`631035dbbadb57a4692ad74b5018d310ccdce169`

## 实现与需求覆盖

[ExperimentRunner](../../../src/Metaheuristics.Experiments/Execution/ExperimentRunner.cs) 要求输出配置并返回 Task；[CaseExecution](../../../src/Metaheuristics.Experiments/Execution/CaseExecution.cs) 统一串行化当前 run 保存、状态和标量累计。[CsvCaseOutput](../../../src/Metaheuristics.Experiments/Output/CsvCaseOutput.cs) 直接格式化当前 run，缓冲只持有字节。公开结果层、位置矩阵和整批结果槽已删除。

以下用例见 [运行回归](../../../tests/Metaheuristics.Tests/Experiments/ExperimentRunnerTests.cs)、[文件集成](../../../tests/Metaheuristics.Tests/Experiments/ExperimentOutputIntegrationTests.cs)与[格式测试](../../../tests/Metaheuristics.Tests/Experiments/CsvOutputTests.cs)。全部自动化用例及下述独立 harness 已通过。

| 需求 | 实现位置 | 测试或基准 | 文档 | 结果 |
| --- | --- | --- | --- | --- |
| FR-001 | OutputOption、CsvExperimentOutput | 必需输出、非法配置、路径碰撞、不覆盖、四进程批次认领 | 用户手册保存与读取；Plan 文件布局 | Passed |
| FR-002 | CsvCaseOutput、CsvFormat | 四类状态、缺失字段、完整 ulong、约束、停止原因及 F3；Core 对照 | 用户手册统计；格式表 | Passed |
| FR-003 | ExperimentCase、SnapshotConditions | 关联复制、列序、一次转换、null/culture/中文/引号/换行；工厂前失败 | 用户手册实际条件；公共 XML | Passed |
| FR-004 | WriteRun、Position | 列开关、非有限 JSON、Reset/重建稳定性、长度/维度；Python 对照 | SavePosition XML；用户手册位置 | Passed |
| FR-005 | WriteTrace | 采集/保存四组合、点对照、失败不提交引用 | SaveTrace XML；用户手册轨迹 | Passed |
| FR-006 | CsvBufferedWriter、Complete | 容量、超大行、余量及故障；真实终止与逐字节截断 | Plan 写入与中断边界；读取脚本 | Passed |
| FR-007 | CaseExecution.Complete/ReleaseSamples | Case 提前可读、取消/预取消补齐、样本受控引用 | 架构所有权；用户手册生命周期 | Passed |
| FR-008 | ExperimentStatisticsCalculator | 可行目标/全部成功成本、无样本、单可行、Infinity/极端值、确定 ticks | 用户手册统计；SPEC-0017 | Passed |
| FR-009 | Tutorial、read_results.py | 30+70 原始样本及来源、Python 重算和 Core 参考 | 用户手册跨批次合并 | Passed |
| FR-010 | Task 入口、CaseExecution | 公共结果类型删除；完整 run/位置/轨迹/异常和标量样本受控引用 | 架构生命周期；API 地图 | Passed |
| FR-011 | ExecutePlan、Group offset/计数 | 初建/重建失败、各阶段取消、维度、[0,0,0,1,1]、并发唯一性、稳定 seed | 开发者手册执行/状态 | Passed |
| FR-012 | Worker 错误边界、Dispose | I/O 不重建、取消并等待 Worker、Write/Flush/Dispose 故障优先级与释放 | Runner XML；用户手册保存错误 | Passed |
| NFR-001 | Core 独立参考、OutputHarness | 固定预算互操作、完整墙钟/写入器成本、分配及资源诊断 | evidence；计时边界及限制 | Passed |

## 工程验证与成本证据

完整命令、退出码和工具版本见 [工程验证记录](./evidence/validation.md)。本机为 Windows x64、Ryzen 7 9800X3D（16 逻辑处理器）、SDK 10.0.400、.NET 10.0.11、Python 3.12.14、DocFX 2.78.5。Release restore/build 通过，构建零警告；标准 MTP 全量 277 项通过、零失败/跳过；完整格式验证、文档验证器及其自测、DocFX warnings-as-errors、普通示例和教程通过。测试及文档工具因主机命名管道权限限制，在授权的提升环境执行；未改变测试行为规避限制。

独立 harness 证据如下：

- [真实进程终止](./evidence/process-termination.json)：后续 run 阻塞时保留 39 条完整记录；下一次写入被截断时保留 1 条，138 字节文件只接受 46 字节完整前缀；均无完成汇总。覆盖 65 个多字节、引号及换行截断边界。
- [同秒跨进程认领](./evidence/concurrent-batches.json)：4 个进程共享时间前缀，得到无后缀及 -01/-02/-03 四批，16 条记录无混批、无残留 claim。
- [Core/Python 互操作](./evidence/interop-summary.json)：30+70 条逐 run 结果对照目标、位置、约束、计数、完整 seed、轨迹及条件；教程另以相同实际配置合并 100 个原始样本，保留来源。
- 生命周期测试在 Case 仍存活时证明 Summary、位置、Trace、Exception 可回收，汇总后必要标量集合也可回收；不只依赖整进程峰值推断。

成本测量保留 [108 行原始数据](./evidence/measurements.csv)、[36 组 Mean/Error 汇总](./evidence/cost-summary.csv)、[环境](./evidence/environment.json)及[方法与结果](./evidence/README.md)。基线为同一源码的连续流逐 run 刷新（容量 1），候选比较 4/16/64/256 KiB；计算参考用相同计划、seed、预算及并发，不写文件。每组 3 次采样，Error 为样本标准误；每次两个 Case、每 Case 两 Group、并发 2，维度 32、迭代 8；微秒工作量每次 400 runs，毫秒工作量每次 48 runs。

64 KiB 相对逐 run 刷新的写入器局部耗时比为约 1.05–1.53；完整实验比为微秒场景 1.17–1.24、毫秒场景 0.99–1.02。相对不保存的计算参考，完整实验比为 0.030–0.881，体现保存仍有成本，尤其逐 run 轨迹文件。相邻容量的均值通常接近，现有三次样本不足以证明某容量通用最优；保留已测 64 KiB 作为折中，不承诺固定加速。分配按相同边界列出，256 KiB 比 64 KiB 额外增加约 384 KiB/双 Case 样本而未显示一致收益。

单次 Duration 只覆盖 Core 执行；完整墙钟包括准备、调度与最终排空。正式计时/分配使用默认 FileStream，另做 90 次同配置资源诊断（180 个 Case 输出），真实 CSV/轨迹流峰值在标量/位置场景均为 2，轨迹场景观测为 3–4（各组最大值为 4），结束均归零。准备阶段单个短命 claim 句柄单独说明、不混入 CSV 流指标；进程总句柄采样仅为辅助。上述配置和 Windows 本机证据不替代 Ubuntu CI 或其他设备实测。

## 两轮审查

普通正确性 review 对照两份 Approved Spec/Plan，检查运行编排、共享状态、取消补齐、计算与保存错误边界、统计、文件格式、示例和文档。发现并关闭两项 P2：跨进程批次命名用 CreateNew 临时 claim 消除目录复用竞态；成本测量为每次样本建立唯一目录，避免递归读入历史批次与旧写入器样本。独立复核确认修复成立，四进程与测量 harness 验证对应行为。

随后由另一代理独立完成过度防御、结构精简与可读性 review，检查 Runner、Case 累计器、统计、输出及测试。落地两项 P3：删除已复制条件字典的重复 HashSet 判重，删除与专门字节写入器测试重叠的旧场景和 ProbeStream。单一 Case 临界区、Group offset/启动事实、必要取消检查、主要异常优先与数值分支均有契约用途，予以保留。新增内部流创建接缝及私有句柄诊断再次从正确性与简洁性复核，无遗留问题。

最终文档核对补齐 OutputOption 的位置特殊浮点与成功轨迹 XML；I/O 故障夹具使用独占文件锁，避免依赖平台对共享读取标志的差异。修复后全量 277 项测试通过；本机执行不代替 Ubuntu CI 实测。

## 现状文档核对

| 文档/章节 | 最终处理 | 更新位置或无需更新的理由 |
| --- | --- | --- |
| [架构概览](../../architecture/overview.md) | 已更新 | 项目职责、重复实验数据流、所有权与生命周期、数值及已知限制说明文件持有结果、Case 标量统计、保存错误与中断边界。 |
| [用户手册](../../guides/user-guide.md) | 已更新 | Experiments 配置、保存与读取、统计和错误处理采用必需输出与 Task；链接实际条件、标准库读取及 30+70 教程。 |
| [开发者手册](../../architecture/developer-guide.md) | 已更新 | 接入 Experiments、职责图和源码地图采用当前 run 提交、Case 统计、文件生命周期及计算/保存异常边界。 |
| [API Overview](../../api/overview.md) | 已更新 | 增加输出选项与执行入口，移除公开结果、矩阵和统计容器；成员契约以源码 XML 为准。 |
| [DocFX 配置](../../../docfx.json) | 已更新 | 资源列表包含实际实验测试源码、读取脚本和稳定证据 CSV/JSON，使指南及验收报告链接可用；API 元数据项目边界保持不变。 |
| [README](../../../README.md) | 已更新 | 实验能力摘要和导航指向文件保存与消费，不复制列格式契约。 |
| [示例](../../../examples/Metaheuristics.ExperimentTutorial/Program.cs) | 已更新 | 四种实验直接 await；条件来自实际配置，--merge-demo 生成 30+70 批次，读取脚本显式选择批次和 Case。 |
| [ENGINEERING](../../../ENGINEERING.md) | 无需更新 | Experiments 仍只依赖 Core；显式配置/工厂、Group 隔离、随机性、数值域及性能证据规则继续成立，未改变持续工程规则。 |
| [Spec 索引](../README.md)、[SPEC-0001](../SPEC-0001-evaluation-special-values/spec.md)、[ADR 索引](../../decisions/README.md) | 已更新 | 结果与样本筛选直接指向本包，单样本规则指向 SPEC-0017；ADR-0028 接替文件所有权，旧 ADR 在状态区明确被替代范围。 |

## 未解决问题

无未解决的实现或审查问题。证据覆盖本机 Windows；未运行 Ubuntu CI，也不对其他设备或未测输入作性能承诺。
