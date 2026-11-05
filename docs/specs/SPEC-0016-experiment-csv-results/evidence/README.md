# SPEC-0016 streaming output evidence

This evidence records implementation commit `631035dbbadb57a4692ad74b5018d310ccdce169`. `measurements.csv` contains 108 timed samples: two workload classes (micro and milli), three output contents (scalar, position, trace), six writer capacities (reference 0, row-flush 1, 4 KiB, 16 KiB, 64 KiB, 256 KiB), and three samples per combination. `cost-summary.csv` aggregates those samples by workload/content/capacity.

## Reproduction and metric definitions

From the repository root, with .NET SDK 10.0.400 and the Release solution built:

```powershell
dotnet run -c Release --no-build --project tests/Metaheuristics.OutputHarness -- measure <fresh-output-root> 3
```

The harness records 108 timed samples and performs a separate resource-diagnostic pass for each output capacity: 90 experiments total, yielding 180 Case outputs. Diagnostic instrumentation is excluded from formal wall-time and allocation samples.

The cost summary reports arithmetic means over three independent samples. Each `*_standard_error_*` field is sample standard deviation divided by √3; it is not a 95% confidence interval. `measurements.csv` contains raw sample values. The `writer_ns_per_record` metric is a separate local writer measurement: it times `WriteRun` calls and Case completion, including serialization of run rows, trace rows, summary output and stream close, but excluding preparation and the initial runs.csv header. It therefore includes output writing costs, not only serialization.

## 64 KiB results

Mean wall time is shown as Mean ± standard error. Writer ratio is the row-flush writer ns/record divided by the 64 KiB writer ns/record. Wall ratios are row-flush/64 KiB and compute-only reference/64 KiB.

| Workload | Content | Wall ms, Mean ± SE | Mean allocated bytes | Writer ns/record | Writer ratio 1/64 KiB | Wall ratio 1/64 KiB | Reference/64 KiB |
|---|---|---:|---:|---:|---:|---:|---:|
| micro | scalar | 4.547 ± 0.036 | 1,408,645 | 8,971 | 1.53× | 1.20× | 0.56× |
| micro | position | 6.151 ± 0.657 | 5,659,397 | 16,224 | 1.35× | 1.17× | 0.34× |
| micro | trace | 39.191 ± 0.927 | 14,401,629 | 177,391 | 1.05× | 1.24× | 0.03× |
| milli | scalar | 23.789 ± 0.218 | 352,341 | 9,200 | 1.35× | 1.02× | 0.88× |
| milli | position | 23.953 ± 0.225 | 862,829 | 12,055 | 1.52× | 1.00× | 0.88× |
| milli | trace | 30.680 ± 0.362 | 1,919,499 | 214,031 | 1.19× | 0.99× | 0.68× |

Observed mean wall time at 64 KiB is about 14–20% lower than row-flush for the micro cases. Milli workloads are close to row-flush, within the scale of the measured sample error. Across 4, 16, 64, and 256 KiB, means are usually close and many error ranges overlap; 64 KiB is not consistently fastest (milli trace favored 256 KiB in this run). Treat 64 KiB as a practical tested buffer choice, not a universal optimum or guaranteed speedup.

The reference is a compute-only diagnostic using matching seeds, grouping, concurrency, and objective, immediately releasing each summary. It is not a public no-output mode. `output_file_handle_peak` counts actual CSV/trace FileStream opens and disposals and returned to zero; scalar/position peaks were always 2, and trace peaks were 3–4 (each grouped maximum was 4). The short-lived preparation claim handle is excluded. `process_handle_peak` samples all process handle types and is auxiliary, not an output-file count. Environment/workload details are in `environment.json`; crash, concurrency and interoperability evidence is in the accompanying JSON files.
