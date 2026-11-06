using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using KrossPlot.Chart;

namespace KrossPlot.Services;

/// <summary>
/// Читает точки из CSV вида «X;Y;C». Версия скелета (T1): десятичный разделитель — «,» или «.»,
/// пустые строки пропускаются; полная проверка с номером строки появится в T2.
/// </summary>
public static class CsvPointReader
{
    public static async Task<IReadOnlyList<PlotPoint>> ReadAsync(Stream stream)
    {
        using var reader = new StreamReader(stream);
        var points = new List<PlotPoint>();
        var lineNo = 0;
        while (await reader.ReadLineAsync() is { } line)
        {
            lineNo++;
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var parts = line.Split(';');
            if (parts.Length != 3)
                throw new FormatException($"Строка {lineNo}: ожидается три значения X;Y;C.");

            points.Add(new PlotPoint(Parse(parts[0], lineNo), Parse(parts[1], lineNo), Parse(parts[2], lineNo)));
        }
        return points;
    }

    private static double Parse(string text, int lineNo)
    {
        var normalized = text.Trim().Replace(',', '.');
        if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            throw new FormatException($"Строка {lineNo}: «{text.Trim()}» — не число.");
        return value;
    }
}
