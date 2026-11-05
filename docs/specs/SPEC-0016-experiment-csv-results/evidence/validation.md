# Validation record

Implementation SHA: `631035dbbadb57a4692ad74b5018d310ccdce169`. All checks below ran on Windows x64 (`Microsoft Windows 10.0.26200`), AMD Ryzen 7 9800X3D, 16 logical processors, .NET SDK 10.0.400 / runtime 10.0.11. The full test suite was run on Windows; Ubuntu CI was not run as part of this evidence.

| Check | Command or configuration | Result |
|---|---|---|
| Restore | `dotnet restore Metaheuristics.NET.slnx --property:NuGetAudit=false -m:1` | Exit 0; solution dependencies restored or already current. |
| Release build | `dotnet build Metaheuristics.NET.slnx -c Release -m:1 --no-restore` | Exit 0; 0 warnings, 0 errors. |
| Tests | `dotnet test --solution Metaheuristics.NET.slnx -c Release --no-build --no-restore` | Exit 0; 277 passed, 0 failed, 0 skipped. Executed with the required elevated sandbox context for named-pipe test infrastructure. |
| Format | `dotnet format Metaheuristics.NET.slnx --no-restore --verify-no-changes`; final test-file change also checked with `--include tests/Metaheuristics.Tests/Experiments/ExperimentOutputIntegrationTests.cs` | Exit 0 for both final format checks. |
| Documentation verifier | `pwsh ./eng/verify-documentation.ps1` and `pwsh ./eng/test-documentation-verifier.ps1` (verifier self-test) | Exit 0; documentation verification passed. |
| DocFX | `dotnet docfx docfx.json --warningsAsErrors` | Exit 0; 0 warnings, 0 errors. |
| Ordinary examples | `dotnet run --project examples/Metaheuristics.Examples -c Release --no-build` | Exit 0; four single-run optimizer examples completed and four CSV Case directories (`sphere-bat`, `sphere-pso`, `sphere-firefly`, `sphere-cuckoo`) each emitted `runs.csv` and `summary.csv`; 16 experiment repetitions total. |
| Tutorial | `dotnet run --project examples/Metaheuristics.ExperimentTutorial -c Release --no-build -- <fresh-output-root>` | Exit 0; four batches with 1/4/2/2 Cases and 3/12/6/6 runs. |
| Merge tutorial and Python reader | Tutorial `--merge-demo <fresh-output-root>`, then `python examples/Metaheuristics.ExperimentTutorial/read_results.py <batch-30> <batch-70> --case-id merge-pso-sphere` | Exit 0; merged 30+70 into 100 runs and 100 objective samples. Mean 0.002227986050665358; sample standard deviation 0.0026283477506487884. Python 3.12.14. |
| Crash/truncation harness | `dotnet run -c Release --no-build --project tests/Metaheuristics.OutputHarness -- verify-crashes <fresh-root>` and `verify-truncation <fresh-root>` | Exit 0; process-termination results in `process-termination.json`; all 65 tested byte boundaries verified. |
| Concurrent batch claims | `dotnet run -c Release --no-build --project tests/Metaheuristics.OutputHarness -- verify-concurrent-batches <fresh-root>` | Exit 0; four processes produced 16 runs in four distinct batches with no mixed content or residual claim files. All batch IDs shared timestamp prefix `261105-154111`, exercising same-second naming collision handling; suffixes are listed in `concurrent-batches.json`. |
| Python interoperability | Harness `interop <fresh-root>`, then `python examples/Metaheuristics.ExperimentTutorial/read_results.py verify <fresh-root>` | Exit 0; 30+70 runs validated against an independent Core reference, including full-width ulong seeds, named position values, multiline text, counters, objectives, and trace counts. Summary in `interop-summary.json`. |
| Performance | `dotnet run -c Release --no-build --project tests/Metaheuristics.OutputHarness -- measure <fresh-root> 3` | Exit 0; 108 raw timing samples and 90 output-stream diagnostic experiments (180 Case outputs). See `measurements.csv`, `cost-summary.csv`, and `README.md`. |

All commands were executed with `-m:1` for the .NET restore/build path where applicable. The test and document tooling needed an elevated local process context because this host restricts named pipes; no test or source behavior was changed to bypass that constraint. Detailed machine logs are retained in the workspace validation log area, not in this portable evidence record.
