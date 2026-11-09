using System;
using System.Globalization;

namespace KrossPlot.Chart;

/// <summary>Диапазон оси, заданный пользователем: от Min до Max, Min строго меньше Max.</summary>
public readonly record struct AxisRange
{
    /// <summary>Диапазон от <paramref name="min"/> до <paramref name="max"/>; оба конечные, min строго меньше max.</summary>
    public AxisRange(double min, double max)
    {
        if (!double.IsFinite(min) || !double.IsFinite(max))
            throw new ArgumentOutOfRangeException(nameof(min), "Границы оси должны быть конечными числами.");
        if (min >= max)
            throw new ArgumentException($"Начало оси ({min}) должно быть меньше конца ({max}).");
        Min = min;
        Max = max;
    }

    /// <summary>Начало оси.</summary>
    public double Min { get; }

    /// <summary>Конец оси.</summary>
    public double Max { get; }

    /// <summary>
    /// Разбирает число, введённое в метку оси: десятичный разделитель «,» или «.», пробелы по краям не важны.
    /// </summary>
    public static bool TryParseValue(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        return double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
               && double.IsFinite(value);
    }
}
