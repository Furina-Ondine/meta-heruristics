using System.Globalization;
using System.Text;

namespace Anastasya.Metaheuristics.Experiments.Output;

internal static class CsvFormat
{
    internal static readonly string[] RunColumns =
    [
        "batch_id", "case_id", "repetition_index", "group_index", "seed", "status", "termination_reason",
        "objective", "is_feasible", "total_violation", "max_violation", "violated_count", "iterations",
        "evaluations", "duration_ms", "planned_runs", "run_group_count", "global_max_concurrency",
        "error_type", "error_message", "trace_file",
    ];

    internal static readonly string[] SummaryColumns =
    [
        "batch_id", "case_id", "status", "planned_runs", "run_group_count", "global_max_concurrency",
        "succeeded_count", "failed_count", "canceled_count", "not_started_count", "feasible_count",
        "infeasible_count", "feasible_rate",
        "objective_sample_count", "objective_minimum", "objective_maximum", "objective_mean", "objective_median", "objective_standard_deviation",
        "iterations_sample_count", "iterations_minimum", "iterations_maximum", "iterations_mean", "iterations_median", "iterations_standard_deviation",
        "evaluations_sample_count", "evaluations_minimum", "evaluations_maximum", "evaluations_mean", "evaluations_median", "evaluations_standard_deviation",
        "duration_sample_count", "duration_minimum_ms", "duration_maximum_ms", "duration_mean_ms", "duration_median_ms", "duration_standard_deviation_ms",
    ];

    internal static readonly string[] TraceColumns =
    [
        "batch_id", "case_id", "repetition_index", "seed", "iterations", "evaluations", "elapsed_ms",
        "objective", "is_feasible", "total_violation", "max_violation", "violated_count",
    ];

    internal static byte[] Record(IEnumerable<string?> fields)
    {
        var text = new StringBuilder();
        foreach (var field in fields)
        {
            if (text.Length > 0)
            {
                text.Append(',');
            }

            text.Append('"').Append(field?.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
        }

        text.Append('\n');
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    internal static string Number<T>(T value)
        where T : IFormattable => value.ToString(null, CultureInfo.InvariantCulture);

    internal static string? Floating(double? value) => value?.ToString("R", CultureInfo.InvariantCulture);

    internal static string? Milliseconds(TimeSpan? value) => value?.TotalMilliseconds.ToString("F3", CultureInfo.InvariantCulture);

    internal static string Position(ReadOnlySpan<double> position)
    {
        var text = new StringBuilder("[");
        for (var index = 0; index < position.Length; index++)
        {
            if (index > 0)
            {
                text.Append(',');
            }

            var value = position[index];
            if (!double.IsFinite(value))
            {
                text.Append('"').Append(value.ToString(CultureInfo.InvariantCulture)).Append('"');
            }
            else
            {
                text.Append(value.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        return text.Append(']').ToString();
    }
}
