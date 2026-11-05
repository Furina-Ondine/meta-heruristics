# SPEC-0016 技术计划

## 元数据

- 状态：`Approved`
- 对应 Spec：[`spec.md`](./spec.md)
- Spec 基线提交：`87cb931b67aac1df720fc670c63d966fb9ca2880`
- 覆盖需求：`FR-001`、`FR-002`、`FR-003`、`FR-004`、`FR-005`、`FR-006`、`FR-007`、`FR-008`、`FR-009`、`FR-010`、`FR-011`、`FR-012`、`NFR-001`
- 批准人：项目作者
- 批准日期：2026-11-05

## 当前实现调查

- [ExperimentCase](../../../src/Metaheuristics.Experiments/Configuration/ExperimentCase.cs) 保存强类型配置、Group 工厂和条件关联；[ExperimentExecutionOptions](../../../src/Metaheuristics.Experiments/Configuration/ExperimentExecutionOptions.cs) 的输出可为空。
- [ExperimentRunner](../../../src/Metaheuristics.Experiments/Execution/ExperimentRunner.cs) 通过 ResolveSeeds / CreatePlans 建立唯一 seed 与 Group 映射，固定数量 Worker 领取计划，CreateSetup 处理首次创建和异常重建。
- CaseResultBuilder 保存全量 run 槽、私有位置快照及缓存的 CaseResult，RunAsync 返回 ExperimentResult；这些持有关系需要移除。
- [统计计算器](../../../src/Metaheuristics.Experiments/Results/ExperimentStatistics.cs) 从 run 集合筛选成功及可行样本，采用排序、Infinity 分类、缩放和补偿求和；单样本标准差已使用 nullable。
- [CSV 输出](../../../src/Metaheuristics.Experiments/Output/CsvExperimentOutput.cs) 已有条件文本快照、目录准备及 Case 写入器，但输入仍依赖公开 run/Case 结果对象。
- 测试、教程和指南消费内存结果；[ADR-0027](../../decisions/0027-run-result-snapshots-and-local-output.md) 规定逐 run 私有快照与部分结果返回，与本方案的文件所有权不一致。

## 方案选择

| 方案 | 适用性与代价 | 选择 |
| --- | --- | --- |
| run 完成即格式化，Case 只累计必要标量 | 完整结果生命周期限于当前处理，精确统计仍有样本空间成本 | 采用 |
| 保留整批结果再导出 | 持有位置、轨迹及异常随 run 数增长，不能满足生命周期要求 | 不采用 |
| 每 run 刷新文件 | 已写内容可见更及时，短 run 的写入成本较高 | 作为测量基线 |
| 有限字节缓冲与 Case 流复用 | 摊薄写入成本，进程终止允许丢失尚未完整写出的近期数据 | 采用 |
| 后台 run 队列、公共 sink 或结果回调 | 增加完整对象持有、生命周期与错误协议 | 不采用 |

## 目标职责模型

| 组件 | 职责与持有数据 |
| --- | --- |
| Case 与调用方工厂 | 强类型配置及独立 Group 组件；条件 map 描述实际采用的信息 |
| Core | 单次执行、Summary 与当前 run 的轨迹采集 |
| RunGroup 执行 | 复用独占 setup，维护该 Group 首个尚未记录的 repetition offset |
| Case 累计器 | 启动事实、完成计数、维度、各状态数量及必要标量样本 |
| 统计计算器 | 从标量样本生成一次最终统计，沿用扩展实数和稳定计算规则 |
| CSV 写入器 | 当前 run 格式化、轨迹、有限字节缓冲、Case 文件收尾及关闭 |
| 外部工具 | 读取文件、解释条件、合并原始样本及后续分析 |

## API 与配置

```csharp
public static Task RunAsync(
    ExperimentDefinition experiment,
    ExperimentExecutionOptions options,
    CancellationToken cancellationToken = default);

public ExperimentExecutionOptions(ExperimentOutputOption output);
public ExperimentOutputOption Output { get; }
```

ExperimentExecutionOptions 的构造器要求非空输出配置；GlobalMaxConcurrency、BaseSeed 和 Seeds 保持现有初始化方式。RunAsync 的 experiment 和 options 均为必需输入，返回 Task；不提供返回结果或关闭输出的公共重载。

ExperimentOutputOption 的构造器为 `(ExperimentOutputType outputType, string outputTarget)`，只读属性为 OutputType 和 OutputTarget。OutputType 当前成员为 Csv；Csv 的 OutputTarget 表示本地根目录。构造时拒绝未定义枚举与空白目标；SavePosition 和 SaveTrace 均为 init 属性，默认 true。TraceOptions 独立决定是否采集。

ExperimentCase<TConfiguration> 保留末尾可选 `IReadOnlyDictionary<string, object?>? conditions = null`；构造时复制键值关联，值对象不深复制。调用方在执行前准备值对象，执行期间不并发修改。准备阶段对每个非空值调用一次默认 ToString()，null 或返回 null 均为空文本，明细与汇总复用同一文本快照。转换异常在工厂启动前传播。

调用示例：

```csharp
var options = new ExperimentExecutionOptions(
    new ExperimentOutputOption(ExperimentOutputType.Csv, "results")
    {
        SavePosition = true,
        SaveTrace = false,
    })
{
    GlobalMaxConcurrency = 2,
    BaseSeed = 10001,
};
await ExperimentRunner.RunAsync(experiment, options, cancellationToken);
```

移除 ExperimentResult、ExperimentCaseResult、ExperimentRunResult、BestPositionMatrix 及整批 run 集合；不返回 OutputTarget、Experiment 级状态或 Duration。调用方从已配置根目录读取产物。仅用于最终统计值的 NumericStatistics、DurationStatistics、ExperimentRunCounts 和 ExperimentStatistics 内收为 sealed record；可推导的计数及比例保持派生属性。累计器和文件写入器使用具有明确生命周期的内部 class，执行状态枚举仅供内部归纳和 CSV 命名。

## 文件布局与格式

### 路径

准备阶段读取一次本地时间，按 invariant culture 的 `yyMMdd-HHmmss` 生成 batch_id，在 OutputTarget 下新建 `batch-{batch_id}`。重名时追加 `-01`、`-02` 等递增后缀；CSV 写入最终带后缀的标识。时间只用于命名，不参与 seed 生成。

Case 目录为 `case-{CaseId}`，保留可用文字，将路径分隔符及非法文件名字符替换为下划线，去除非法结尾字符。转换后或大小写比较重名时按 Case 声明序号追加不重复后缀；目录必须是批次目录的直接子目录，CSV 中的 case_id 保持原值。

Case 内为 runs.csv、summary.csv，轨迹为 `traces/run-000000.csv`，数字取 repetition 下标，至少六位、不截断。全部文件使用新建语义，禁止覆盖。先完成全部条件校验和转换，再创建批次、Case 目录及 runs.csv 表头；SaveTrace 为 true 时准备 traces 目录。准备失败不调用工厂，可以留下新建目录或表头，不删除已有产物。

### CSV 规则

- UTF-8 无 BOM，逗号分隔，记录以 LF 结束。每个字段加双引号，内部双引号加倍；中文、逗号、CR/LF 原样保留。
- 库生成的有限浮点用 invariant culture 往返格式，Infinity 为 `Infinity` / `-Infinity`。整数完整十进制，布尔为 `true` / `false`，状态与停止原因使用成员名，缺失为空字段。
- 时间以 TotalMilliseconds、invariant culture、F3 输出；`0.000` 是有值。内部计算继续使用完整精度。
- 条件键按 Ordinal 排序，直接追加为列，不加前缀；值使用默认 ToString() 的文本，不推断类型或重写 culture。
- 空白键、Ordinal 重复键，以及与 runs/summary 固定列并集重名的键在启动前抛 ArgumentException；保留可选 position 作为固定列名，避免开关改变冲突含义。trace 不追加条件列。
- null 与空文本在 CSV 中同为空；seed 读取按文本或完整 ulong，不能先转 double。

| 文件 | 固定列顺序 |
| --- | --- |
| runs.csv | batch_id, case_id, repetition_index, group_index, seed, status, termination_reason, objective, is_feasible, total_violation, max_violation, violated_count, iterations, evaluations, duration_ms, planned_runs, run_group_count, global_max_concurrency, error_type, error_message, trace_file；SavePosition 时追加 position |
| summary.csv | batch_id, case_id, status, planned_runs, run_group_count, global_max_concurrency, succeeded_count, failed_count, canceled_count, not_started_count, feasible_count, infeasible_count, feasible_rate；随后四组指标 |
| traces/run-*.csv | batch_id, case_id, repetition_index, seed, iterations, evaluations, elapsed_ms, objective, is_feasible, total_violation, max_violation, violated_count |

runs 与 summary 在固定列后追加条件列。汇总四组依次为 objective、iterations、evaluations、duration；每组为 sample_count、minimum、maximum、mean、median、standard_deviation，例如 objective_sample_count。duration 除 sample_count 外均在末尾加 `_ms`。无样本时 sample_count 为零，其余为空；每个 Case 一条汇总记录。

error_type 为异常类型全名，error_message 为 Message；成功和未开始为空。失败、取消和未开始行没有 Summary，评价、停止原因、运行计数、耗时及位置均为空，不读取失效 Optimizer。

position 为 JSON 数组：有限分量是数值 token，非有限分量是字符串 `"NaN"`、`"Infinity"`、`"-Infinity"`，再按 CSV 规则转义。读取示例显式还原命名浮点，不替换成 null。

trace_file 相对 Case 目录；仅在非空轨迹完整写完并关闭后填写。未采集、无轨迹或关闭保存时为空。trace 不重复条件文本，以批次、Case、repetition 和 seed 关联明细。

## 执行与统计生命周期

1. 验证输入，复制显式 seed 前缀，ResolveSeeds / CreatePlans 一次建立 seed、GroupIndices 与稳定身份；输出准备完成后启动有界 Worker。
2. Case 累计器保存一个原子启动计数及剩余 Group 数。每个 Group 由一个 Worker 顺序执行，维护首个尚未记录的 offset；Case 不再预分配 run 结果槽。
3. setup 为空时经过唯一 CreateSetup。第一次有效 setup 原子确立 Case 维度；后续 Group 或重建维度不一致按对应创建失败处理。成功位置只核对长度，不扫描分量合法性。
4. 执行计算及位置长度检查属于计算异常边界。正常完成后，在该边界之外、Case 的统一临界区内读取当前 Summary 和借用位置，写完轨迹并格式化 run 记录，再累计统计及推进 offset；下一次 Reset 之前完成这一步，不创建长期位置快照。
5. run 普通异常写 Failed，推进 offset 并丢弃 setup，下一个 run 经过同一创建入口。运行中符合实验令牌条件的 OperationCanceledException 写当前 Canceled 后结束 Group；未请求取消的该异常仍按 Failed。创建普通异常逐条写剩余 Failed；创建取消保留剩余待补齐状态。
6. 每个正常退出的已领取 Group 递减 Case 剩余数，最后一个负责唯一收尾。未领取 Group 不假装完成；全部 Worker 退出后，RunAsync 对尚未收尾的 Case 收尾。
7. Case 收尾按各 Group offset 补写剩余 NotStarted，排空明细缓冲，计算一次统计并写 summary，然后释放标量样本和文件流；不缓存 CaseResult 或汇总供批次返回。

Case 状态按统一规则归纳：没有 Group 启动为 NotStarted；已启动且有 Canceled 或 NotStarted 为 Canceled；否则有 Failed 为 Failed，其余为 Succeeded。工厂已进入但尚无成功 run 的取消仍由启动事实识别。

### 统计持有数据

成功 run 向 Case 提交迭代数、评价次数和耗时 ticks；成功且可行时另提交目标值。累计各状态及可行计数，不保存 Summary、位置、Trace、Exception 或完整 run 包装对象。未成功的 run 仅累计状态。

样本按实际完成量追加，不预先为所有计划 run 分配完整结果。成本标量可使用内部值类型样本，目标值使用单独的标量集合；不把身份和异常带入样本。精确中位数需要的存储随样本量增长，Case 汇总后立即解除持有。

计算器从这些标量集合计算统计；保留 Infinity 分类、排序、缩放、补偿求和、n - 1 分母及 [SPEC-0017](../SPEC-0017-single-sample-standard-deviation/plan.md) 的未定义表示。空集合不调用非空计算入口；计数来自实际输入，可行率分母为成功数。CSV 使用这一次计算结果，不再统计一遍。

## 文件写入与中断边界

每 Case 由累计器持有一个锁，统一保护轨迹、run 格式化与写入、共享状态计数、标量样本追加，以及汇总和文件关闭；写入器在该锁下调用，不再建立另一套 Case 锁。不同 Case 独立。写入器直接接收当前 run 的身份、Summary、借用位置或异常并立即转为文本；不要求构造 ExperimentRunResult。缓冲仅持有固定容量字节，不设置 run 队列或后台线程。

- 初始化以 CreateNew 写入并关闭明细表头，首次提交记录时打开追加流；此后复用至 Case 收尾，允许其他读取者读取已写内容，不读回或改写旧记录。
- 有轨迹时先直接新建对应 CSV，刷新并关闭后再提交引用该轨迹的 run 行。当前轨迹处理后解除引用。
- 完整 run 行先格式化为 UTF-8 字节再交给有界缓冲，容量触发批量写出并排出流的进程内缓冲。超大单行直接写出，不扩大持久缓冲。不逐 run Flush，不增加定时器或公开刷新配置。
- run 的保存完成边界是轨迹已关闭且完整 CSV 行连同 LF 已写出进程内缓冲；仅提交缓冲不算保存完成。
- Case 收尾用 Flush(false) 排空余量并关闭明细，再以 CreateNew 直接写 summary，刷新关闭；只有表头和完整汇总行可读取时才使用汇总。
- 协作取消仍完成全部收尾，不将已取消的优化令牌用于保存。不使用临时文件、重命名、Flush(true) 或 WriteThrough。

追加写入不保证整条记录原子性。进程中断后，读取工具只接收引号外以 LF 结束的完整记录；按字节跟踪引号及转义，截到完整边界后再解码 UTF-8，兼容嵌入换行和末尾半个字符。正常文件可直接用标准 CSV 工具读取。

轨迹或汇总也可能只有表头或残缺尾部；未被完整 run 行引用的轨迹不能作为已保存 run，不完整 summary 不作为汇总使用。恢复范围针对进程退出，操作系统缓存由系统管理；不承诺断电事务或固定可丢失 run 数。

## 错误、取消与资源

准备错误直接传播且不调用工厂。运行中的保存异常越过计算 catch，使 Worker 失败；关联 CancellationTokenSource 停止投放并协作取消其余工作，Task.WhenAll 等待 Worker 全部退出后传播异常。已成功计算的 run 不因保存错误改标 Failed，也不以重建算法处理 I/O。

调用方协作取消停止计算及新 Group 投放，补齐文件后 Task 正常完成；逐 Case 状态及数量记录在 CSV。保存已出错时不补写全批汇总，已完整收尾的 Case 保持可用。

所有文件流在 finally 释放，Case 正常收尾提前释放。关闭过程遍历全部 Case；主操作和清理均失败时保留主异常，没有主异常时报告关闭错误。任意用户代码不观察取消时须等其返回。统计和保存发生在单次 OptimizationRunner.Execute 之后，不计入 run Duration；完整实验成本由外部 Stopwatch 覆盖准备、调度、保存与最终收尾。

## 信任与验证位置

| 数据 | 验证位置与次数 | 失败语义 |
| --- | --- | --- |
| 必需输出、类型和目标 | 配置构造一次；输入对象及并发度在 Runner 入口验证 | null、未定义枚举、空白目标或无效并发立即拒绝 |
| 条件 | Case 复制关联；准备阶段一次校验表头和转换值 | 冲突或转换异常在工厂前传播 |
| 文件位置 | 准备阶段解析绝对路径并新建目录和文件 | 文件系统异常传播，已有产物不覆盖 |
| 维度及位置长度 | 每次 setup 核对唯一维度，每次成功输出前核对长度 | 维度冲突按创建失败，位置形状错误按计算失败 |
| 数值与轨迹 | 使用 Core 已建立的 Summary 及标量样本 | 不重复评估或验证候选分量 |
| 并发及收尾 | Case 锁、单 Worker Group offset、原子完成计数 | 无重复行、交错字节或重复汇总 |

## 删除范围与文档影响

删除公开结果层、矩阵入口、批次结果聚合、整批 run 槽及逐 run 位置复制。ExperimentExecutionState 和重复创建/状态分支不保留；维度验证、稳定身份、失败重建与取消规则由明确的执行字段承担。残留搜索覆盖 src、tests、examples 和现状指南中的类型名及成员名，不为旧消费者保留转发壳。

| 区域 | 处理及验证 |
| --- | --- |
| Core / Algorithms | 执行、随机性及依赖保持；以固定预算参考与全量回归确认 |
| Experiments | 必需配置、Task 入口、标量累计、内部统计记录和直接 CSV 输入；API 与生命周期验证 |
| Tests / 验证 harness | 文件取代返回对象断言，加入持有数据、故障、进程终止及格式测试；测试友元只供内部注入 |
| Examples | 教程直接 await，条件来自实际配置；使用输出目录和读取脚本检查结果，演示 30+70 样本合并 |
| [用户手册](../../guides/user-guide.md) | 保存与读取、必要配置、统计范围、失败与取消；引用可运行教程与格式约定 |
| [API Overview](../../api/overview.md) | 保留配置及执行入口，移除公开结果/矩阵/统计类型引用 |
| [开发者手册](../../architecture/developer-guide.md) | 更新结果生命周期、标量累计、错误边界、源码地图及职责图 |
| [架构概览](../../architecture/overview.md) | 项目职责、重复实验数据流、所有权及已知限制反映文件消费与 Case 统计生命周期 |
| [README](../../../README.md) | 核对实验能力摘要与教程导航，不复制文件契约 |
| [ENGINEERING](../../../ENGINEERING.md) | 依赖、配置/工厂、随机性和状态隔离规则仍适用；验证无跨层职责变化 |
| Spec / ADR 索引 | 统计条款分工和文件所有权决策入口与目标一致 |

## 需求—验证设计

| 需求 | 验证及证据 |
| --- | --- |
| FR-001 | 必需输出配置、空目标与非法类型；不同条件 Case；时间命名与重名后缀；Case 字符转换、大小写碰撞及直接子目录约束；已有文件不覆盖 |
| FR-002 | 解析四类状态并对照计划及 Core 参考；ulong.MaxValue seed、全部约束字段、F3、缺失与零 |
| FR-003 | 复制关联；ToString 一次调用及 null 返回；culture、中文、引号、换行；非法及冲突表头/转换异常在工厂前失败 |
| FR-004 | 位置列开关、缺失与数组顺序；NaN/正负 Infinity JSON 还原；Reset/重建后的文件内容稳定，关闭位置无长期副本 |
| FR-005 | 采集与保存四组合，采样点逐项对应；轨迹关闭前不提交引用行，关闭导出不累计轨迹 |
| FR-006 | 容量触发、非逐条写调用、超大行、正常/取消余量；真实终止以及 UTF-8/引号/换行逐字节截断 |
| FR-007 | 屏障阻塞另一个 Case，已结束 Case 汇总完整可读且样本已释放；完成、协作取消和预取消覆盖全部计划行 |
| FR-008 | 可手算混合集；无成功、无可行、单可行/多成功、相同有限值、Infinity 与极端有限值；确定 ticks 验证耗时，不能从已舍入明细反算精确标准差 |
| FR-009 | 运行 30 与 70 次批次，Python/R 按原始明细重算并保留来源、完整 seed；显式核对条件，禁用名称的自动缺失推断 |
| FR-010 | API 返回 Task 且无公开结果层；内部保留字段、受控引用生命周期及分配证据；当前 run/Case 收尾后位置、轨迹、异常和标量样本解除持有 |
| FR-011 | 初建/重建失败、运行异常后重建、工厂/运行/预取消；映射 [0,0,0,1,1]、固定 seed、并发无重复与遗漏 |
| FR-012 | Stream 写入/Flush/Dispose 注入；真实路径故障在计算 catch 外传播，不触发重建；主要异常优先，成功/取消/异常路径均释放句柄 |
| NFR-001 | 标准 CSV/JSON 与 Python/R 读取；固定预算下与 Core 参考对照目标、约束、位置、计数及轨迹身份，时间只核对格式及计时边界 |

并发测试用屏障或信号，不以固定 Sleep 推断进度。内部字节写入器接受 Stream；验证失败清理时不额外建立公共文件系统抽象。生命周期测试结合明确的内部持有数据检查和受控对象引用，避免只用整进程内存峰值推断泄漏。

终止 harness 场景一：先触发一批保存，再让后续 run 在确定入口发出信号并阻塞，父进程核对完整记录后终止；覆盖仍有未写完余量的情况。场景二：Stream 装饰器将下一批的指定前缀写入真实 FileStream 并刷新，发出信号后阻塞，父进程终止。另对多字节、引号和嵌入换行输出逐字节截断，验证不接受半条记录。临时数据使用测试临时目录并清理。

## 保存成本与验收

测量相同 seed、预算、Case/Group 和内容下的连续流逐 run 刷新与 4/16/64/256 KiB 缓冲，依据结果选择内部容量。仅标量、含位置和含轨迹分别覆盖微秒及毫秒级真实计算，记录实际 run 耗时，不以 Sleep 模拟。计算参考驱动使用相同计划和并发，执行后立即释放结果，不写文件；它仅用于测量计算成本，不形成公共无输出模式。

报告写入器每条成本、包含排空的完整实验墙钟、分配、活跃文件句柄峰值，以及相对逐 run 刷新和计算参考的比值。区分轨迹文件成本和不同中断损失边界。保留输入、环境、源码身份、补丁/参考驱动、采样配置、误差和复现命令，精选报告进入本包 evidence；不提前承诺吞吐或内存加速。

实现后先进行普通正确性 review，再独立进行过度防御、结构精简与可读性 review，记录发现、处置及必要复测。运行和日志整理交给 Luna，负责人整合判断。

最终执行 Release restore/build/test、格式验证、文档验证器及自测、DocFX warnings-as-errors、教程、读取脚本和终止 harness。文件验证区分本机 Windows 与仓库 CI 环境的实际覆盖；无平台证据的项目明确记录，不把编译成功视为执行验证。Verification 按最终交付核对全部需求及现状文档。

## ADR 与风险

以新 ADR 明确采用文件持有实验结果、当前 run 处理及 Case 标量累计，替代 ADR-0027 的逐 run 私有快照和返回部分结果条款；保留 CSV 属于 Experiments、有限缓冲和 I/O 异常边界。Core 借用位置、Group 隔离及异常后丢弃 Optimizer 的协议继续有效。

主要风险是取消补齐 offset 错位、最后一个 Group 的收尾竞态、统计样本意外持有完整对象、残缺 CSV 尾部及清理异常覆盖主因；以上进度、屏障、持有数据、截断及故障测试分别验证。新增公开保存状态、自动重试、恢复或用户释放协议均超出本方案，须按 Spec/Plan 审批流程处理。
