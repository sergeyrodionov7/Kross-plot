using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using KrossPlot.Chart;

namespace KrossPlot.Services;

/// <summary>Ошибка в CSV-файле. Сообщение уже готово для показа пользователю и содержит номер строки.</summary>
public sealed class CsvFormatException(string message, int? lineNumber = null) : FormatException(message)
{
    /// <summary>Номер строки файла (с 1), в которой найдена ошибка; null — ошибка относится ко всему файлу.</summary>
    public int? LineNumber { get; } = lineNumber;
}

/// <summary>
/// Читает точки из CSV вида «X;Y;C».
/// Правила: разделитель значений — «;», десятичный разделитель — «,» или «.» (можно вперемешку),
/// пробелы вокруг значений и пустые строки пропускаются, C — от 0 до 100, точек не больше 30 000.
/// При первой же ошибке чтение останавливается: файл либо загружается целиком, либо не загружается вовсе.
/// </summary>
public static class CsvPointReader
{
    /// <summary>Наибольшее число точек в одном файле (требование Н3).</summary>
    public const int MaxPoints = 30_000;

    private static readonly string[] ColumnNames = ["X", "Y", "C"];

    /// <summary>
    /// Читает все точки из потока. Пустые строки пропускает.
    /// Ошибка формата, больше 30 000 точек или ни одной точки — CsvFormatException с номером строки.
    /// </summary>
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

            if (points.Count == MaxPoints)
                throw new CsvFormatException("Больше 30 000 точек — файл не загружен.", lineNo);

            points.Add(ParseLine(line, lineNo));
        }

        if (points.Count == 0)
            throw new CsvFormatException("В файле нет ни одной точки.");

        return points;
    }

    /// <summary>Разбирает одну строку «X;Y;C»; номер строки нужен только для текста ошибки.</summary>
    public static PlotPoint ParseLine(string line, int lineNo)
    {
        var parts = line.Split(';');
        if (parts.Length != 3)
            throw new CsvFormatException($"Строка {lineNo}: нужно 3 значения X;Y;C, а найдено {parts.Length}.", lineNo);

        var x = ParseNumber(parts[0], 0, lineNo);
        var y = ParseNumber(parts[1], 1, lineNo);
        var c = ParseNumber(parts[2], 2, lineNo);
        if (c is < 0 or > 100)
            throw new CsvFormatException($"Строка {lineNo}: C должно быть от 0 до 100, а указано {c.ToString(CultureInfo.InvariantCulture)}.", lineNo);

        return new PlotPoint(x, y, c);
    }

    /// <summary>Разбирает одно число; принимает и точку, и запятую. Не число, NaN или бесконечность — ошибка с номером строки и столбцом.</summary>
    private static double ParseNumber(string text, int column, int lineNo)
    {
        var trimmed = text.Trim();
        var normalized = trimmed.Replace(',', '.');
        // NaN и бесконечность double.TryParse принимает, но точкой на графике они быть не могут.
        if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
            throw new CsvFormatException($"Строка {lineNo}: {ColumnNames[column]} не число («{trimmed}»).", lineNo);
        return value;
    }
}
