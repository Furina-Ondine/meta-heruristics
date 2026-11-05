"""Read complete CSV records and recompute statistics from explicitly selected batches."""

import argparse
import csv
import io
import json
import math
from pathlib import Path
import re
import statistics
import sys


def complete_records(data: bytes) -> bytes:
    """Ignore a possibly torn UTF-8/CSV tail, including embedded quoted newlines."""
    quoted = False
    boundary = 0
    for index, value in enumerate(data):
        if value == 34:
            # Two escaped quotes toggle twice, leaving the quote state unchanged.
            quoted = not quoted
        elif value == 10 and not quoted:
            boundary = index + 1
    return data[:boundary]


def read_csv(path: Path) -> list[dict[str, str]]:
    text = complete_records(path.read_bytes()).decode("utf-8")
    return list(csv.DictReader(io.StringIO(text, newline=""), strict=True))


def read_position(text: str) -> list[float] | None:
    if not text:
        return None
    return [float(value) for value in json.loads(text)]


def load_runs(batches: list[Path], case_id: str) -> list[dict[str, str]]:
    rows = []
    for batch in batches:
        for path in batch.glob("case-*/runs.csv"):
            for row in read_csv(path):
                if row["case_id"] == case_id:
                    row["source_batch"] = str(batch.resolve())
                    rows.append(row)
    return rows


def assert_number(actual: str | float, expected: str | float) -> None:
    left, right = float(actual), float(expected)
    assert (math.isnan(left) and math.isnan(right)) or left == right or math.isclose(
        left, right, rel_tol=1e-12, abs_tol=1e-12), (actual, expected)


def verify(root: Path) -> None:
    """Check the runnable OutputHarness interop fixture with Python's CSV/JSON readers."""
    expected = {(row["BatchRuns"], row["RepetitionIndex"]): row
                for row in json.loads((root / "expected.json").read_text(encoding="utf-8"))}
    batches = sorted(root.glob("batch-*"))
    rows = load_runs(batches, "interop")
    assert len(expected) == len(rows) == 100
    assert sorted(int(row["planned_runs"]) for row in rows) == [30] * 30 + [70] * 70
    identities = [(row["batch_id"], row["case_id"], row["repetition_index"], row["seed"])
                  for row in rows]
    assert len(set(identities)) == 100
    milliseconds = re.compile(r"^\d+\.\d{3}$")
    for row in rows:
        reference = expected[int(row["planned_runs"]), int(row["repetition_index"])]
        assert row["seed"] == reference["Seed"]
        assert 0 <= int(row["seed"]) <= (1 << 64) - 1
        assert row["status"] == "Succeeded" and row["termination_reason"] == "MaxIterations"
        assert int(row["iterations"]) == reference["Iterations"]
        assert int(row["evaluations"]) == reference["Evaluations"]
        assert milliseconds.fullmatch(row["duration_ms"])
        assert_number(row["objective"], reference["Objective"])
        assert row["is_feasible"] == str(reference["IsFeasible"]).lower()
        assert_number(row["total_violation"], reference["TotalViolation"])
        assert_number(row["max_violation"], reference["MaxViolation"])
        assert int(row["violated_count"]) == reference["ViolatedCount"]
        position = read_position(row["position"])
        assert position is not None and len(position) == len(reference["Position"])
        for component, original in zip(position, reference["Position"]):
            assert_number(component, original)
        assert row["study"] == "NA" and row["nullable"] == ""
        assert row["text"] == '中文,"quoted"\r\n第二行'
        assert row["default_format"] == "1,25"
        trace_path = Path(row["source_batch"]) / "case-interop" / row["trace_file"]
        points = read_csv(trace_path)
        assert len(points) == reference["TracePoints"]
        for index, point in enumerate(points):
            assert point["batch_id"] == row["batch_id"] and point["case_id"] == row["case_id"]
            assert point["seed"] == row["seed"] and point["repetition_index"] == row["repetition_index"]
            assert int(point["iterations"]) == index and int(point["evaluations"]) == index + 1
            assert milliseconds.fullmatch(point["elapsed_ms"])
            assert_number(point["objective"], reference["Objective"])
            for column in ("is_feasible", "total_violation", "max_violation", "violated_count"):
                assert point[column] == row[column]

    for batch in batches:
        summary_path = batch / "case-interop" / "summary.csv"
        summaries = read_csv(summary_path)
        assert len(summaries) == 1
        summary = summaries[0]
        batch_rows = [row for row in rows if row["source_batch"] == str(batch.resolve())]
        count = len(batch_rows)
        assert count in (30, 70) and int(summary["planned_runs"]) == count
        assert summary["status"] == "Succeeded" and int(summary["succeeded_count"]) == count
        assert all(summary[column] == "0" for column in
                   ("failed_count", "canceled_count", "not_started_count", "infeasible_count"))
        assert int(summary["feasible_count"]) == count and summary["feasible_rate"] == "1"
        for prefix, column in (("objective", "objective"), ("iterations", "iterations"), ("evaluations", "evaluations")):
            values = [float(row[column]) for row in batch_rows]
            assert int(summary[f"{prefix}_sample_count"]) == count
            for suffix, value in (("minimum", min(values)), ("maximum", max(values)),
                                  ("mean", statistics.mean(values)), ("median", statistics.median(values)),
                                  ("standard_deviation", statistics.stdev(values))):
                assert_number(summary[f"{prefix}_{suffix}"], value)
        assert int(summary["duration_sample_count"]) == count
        assert all(milliseconds.fullmatch(summary[f"duration_{metric}_ms"])
                   for metric in ("minimum", "maximum", "mean", "median", "standard_deviation"))
        for column in ("study", "nullable", "text", "default_format"):
            assert summary[column] == batch_rows[0][column]

    samples = [float(row["objective"]) for row in rows]
    reference_samples = [row["Objective"] for row in expected.values()]
    assert_number(statistics.mean(samples), statistics.mean(reference_samples))
    assert_number(statistics.stdev(samples), statistics.stdev(reference_samples))
    report = {"verified_runs": 100, "batch_sizes": [30, 70],
              "merged_mean": statistics.mean(samples), "merged_standard_deviation": statistics.stdev(samples),
              "identities": identities, "source_batches": sorted({row["source_batch"] for row in rows})}
    print(json.dumps(report, ensure_ascii=False, indent=2))


def main() -> None:
    if len(sys.argv) > 1 and sys.argv[1] == "verify":
        if len(sys.argv) != 3:
            raise SystemExit("usage: read_results.py verify <OutputHarness-interop-directory>")
        verify(Path(sys.argv[2]))
        return

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("batches", type=Path, nargs="+")
    parser.add_argument("--case-id", required=True,
                        help="Explicitly select a case whose actual conditions you have checked.")
    args = parser.parse_args()
    rows = load_runs(args.batches, args.case_id)
    samples = [float(row["objective"]) for row in rows
               if row["status"] == "Succeeded" and row["is_feasible"] == "true"]
    # Keep seed as decimal text. Batch identity distinguishes repeated seeds.
    identities = [(row["batch_id"], row["case_id"], row["repetition_index"], row["seed"])
                  for row in rows]
    finite = all(math.isfinite(value) for value in samples)
    print(json.dumps({"runs": len(rows), "objective_samples": len(samples),
                      "mean": statistics.mean(samples) if samples and finite else None,
                      "standard_deviation": statistics.stdev(samples)
                      if len(samples) > 1 and finite else None,
                      "identities": identities,
                      "source_batches": sorted({row["source_batch"] for row in rows})}, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
