using System.Globalization;
using System.Text;
using Anastasya.Metaheuristics.Core.Problems;

namespace Anastasya.Metaheuristics.Experiments.Output;

internal static class CsvFormat
{
    internal static string Escape(string? field)
    {
        if (field is null)
        {
            return string.Empty;
        }

        return field.AsSpan().IndexOfAny(",\"\r\n") >= 0
            ? $"\"{field.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
            : field;
    }

    internal static void AppendField(StringBuilder row, string? field) => row.Append(',').Append(Escape(field));

    internal static void AppendMilliseconds(StringBuilder row, TimeSpan? duration) =>
        row.Append(CultureInfo.InvariantCulture, $",{duration?.TotalMilliseconds:F3}");

    internal static void AppendEvaluation(StringBuilder row, Evaluation? evaluation)
    {
        var constraints = evaluation?.Constraints;
        var feasible = constraints?.IsFeasible switch
        {
            true => "true",
            false => "false",
            null => null,
        };

        row.Append(CultureInfo.InvariantCulture,
            $",{evaluation?.Objective:R},{feasible},{constraints?.TotalViolation:R},{constraints?.MaxViolation:R},{constraints?.ViolatedCount}");
    }

    internal static void AppendPosition(StringBuilder row, ReadOnlySpan<double> position, bool hasPosition)
    {
        row.Append(',');
        if (!hasPosition)
        {
            return;
        }

        // 整个 JSON 数组占一个 CSV 字段，非有限分量的 JSON 字符串引号按 CSV 规则加倍。
        row.Append("\"[");
        for (var index = 0; index < position.Length; index++)
        {
            if (index != 0)
            {
                row.Append(',');
            }

            var value = position[index];
            if (double.IsFinite(value))
            {
                row.Append(CultureInfo.InvariantCulture, $"{value:R}");
            }
            else
            {
                row.Append(CultureInfo.InvariantCulture, $"\"\"{value:R}\"\"");
            }
        }

        row.Append("]\"");
    }
}
