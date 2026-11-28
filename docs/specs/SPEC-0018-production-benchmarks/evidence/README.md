# SPEC-0018 基准数据

`baseline.csv` 汇总 340 个实际用例。每行用 `Layer`、`Benchmark` 和 `Parameters` 标识。均值与误差来自独立时间运行，托管分配来自同一用例的独立 `--memory` 运行。单位沿用 BenchmarkDotNet，`KB` 表示 1,024 字节。

源码版本、运行环境、命令及计量边界见[验证报告](../verification.md)。
