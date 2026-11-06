using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using KrossPlot.Chart;

namespace KrossPlot.Services;

/// <summary>
/// Выгружает точки в CSV «X;Y;C» — тот же формат, что читает <see cref="CsvPointReader"/>.
/// Десятичный разделитель — точка, числа без потери точности: файл открывается обратно и даёт те же точки.
/// </summary>
public static class CsvPointWriter
{
    public static async Task WriteAsync(Stream stream, IReadOnlyList<PlotPoint> points)
    {
        // Без отметки BOM: такой файл одинаково читают Excel, LibreOffice и текстовые редакторы.
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
        foreach (var p in points)
            await writer.WriteLineAsync(FormatLine(p));
    }

    /// <summary>Одна строка «X;Y;C». «R» — кратчайшая запись, из которой число восстанавливается точно.</summary>
    public static string FormatLine(PlotPoint p) =>
        string.Join(';', Format(p.X), Format(p.Y), Format(p.C));

    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
