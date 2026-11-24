using System.Text;
using CrossPlot.Chart;
using CrossPlot.Services;

namespace CrossPlot.Tests;

/// <summary>
/// Проверки чтения CSV (задача T2, история US-1, сценарий 2).
/// Случаи взяты из таблицы крайних случаев этапа 2 на доске.
/// </summary>
public class CsvPointReaderTests
{
    /// <summary>Читает точки из текста CSV, как из файла.</summary>
    private static Task<IReadOnlyList<PlotPoint>> Read(string csv) =>
        CsvPointReader.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(csv)));

    /// <summary>Читает текст CSV и проверяет, что чтение кончилось ошибкой формата; возвращает эту ошибку.</summary>
    private static async Task<CsvFormatException> ReadError(string csv) =>
        await Assert.ThrowsAsync<CsvFormatException>(() => Read(csv));

    /// <summary>Проверяемый сценарий: Эталонный пример с запятой и точкой в одном файле.</summary>
    [Fact]
    public async Task Эталонный_пример_с_запятой_и_точкой_в_одном_файле()
    {
        var points = await Read("1,5;2;40\n3.25;-1;100\n0;0;0\n");

        Assert.Equal([new PlotPoint(1.5, 2, 40), new PlotPoint(3.25, -1, 100), new PlotPoint(0, 0, 0)], points);
    }

    /// <summary>Проверяемый сценарий: Пробелы вокруг значений и пустые строки пропускаются.</summary>
    [Fact]
    public async Task Пробелы_вокруг_значений_и_пустые_строки_пропускаются()
    {
        var points = await Read("\n 1 ; 2 ; 3 \r\n\r\n4;5;6\n\n");

        Assert.Equal([new PlotPoint(1, 2, 3), new PlotPoint(4, 5, 6)], points);
    }

    /// <summary>Проверяемый сценарий: Не три значения сообщение с номером строки.</summary>
    [Fact]
    public async Task Не_три_значения_сообщение_с_номером_строки()
    {
        var error = await ReadError("1;1;1\n2;2;2\n3;3;3\n4;4;4\n5;5;5\n6;6;6\n1;2\n");

        Assert.Equal(7, error.LineNumber);
        Assert.StartsWith("Строка 7: нужно 3 значения", error.Message);
    }

    /// <summary>Проверяемый сценарий: Не число называет столбец.</summary>
    [Theory]
    [InlineData("a;2;5", "X")]
    [InlineData("1;b;5", "Y")]
    [InlineData("1;2;c", "C")]
    [InlineData("1;NaN;5", "Y")]
    [InlineData("1;2;", "C")]
    public async Task Не_число_называет_столбец(string row, string column)
    {
        var error = await ReadError($"1;1;1\n2;2;2\n{row}\n");

        Assert.Equal(3, error.LineNumber);
        Assert.StartsWith($"Строка 3: {column} не число", error.Message);
    }

    /// <summary>Проверяет, что CSV со значением C вне 0–100 загружается с C=0, сохраняя X и Y.</summary>
    [Theory]
    [InlineData("1;2;101")]
    [InlineData("1;2;-0,5")]
    public async Task C_вне_диапазона_0_100(string row)
    {
        var points = await Read(row);

        Assert.Equal(0, Assert.Single(points).C);
    }

    /// <summary>Проверяемый сценарий: Границы 0 и 100 допустимы.</summary>
    [Theory]
    [InlineData("1;2;0")]
    [InlineData("1;2;100")]
    public async Task Границы_0_и_100_допустимы(string row)
    {
        var points = await Read(row);

        Assert.Single(points);
    }

    /// <summary>Проверяемый сценарий: Ровно 30000 точек загружаются.</summary>
    [Fact]
    public async Task Ровно_30000_точек_загружаются()
    {
        var points = await Read(Rows(30_000));

        Assert.Equal(30_000, points.Count);
    }

    /// <summary>Проверяемый сценарий: Строка 30001 файл не загружен.</summary>
    [Fact]
    public async Task Строка_30001_файл_не_загружен()
    {
        var error = await ReadError(Rows(30_001));

        Assert.Equal(30_001, error.LineNumber);
        Assert.Equal("Больше 30 000 точек — файл не загружен.", error.Message);
    }

    /// <summary>Проверяемый сценарий: Пустой файл ошибка.</summary>
    [Fact]
    public async Task Пустой_файл_ошибка()
    {
        var error = await ReadError("\n\n");

        Assert.Null(error.LineNumber);
    }

    /// <summary>Текст CSV из <paramref name="count"/> правильных строк «номер;1;50».</summary>
    private static string Rows(int count)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < count; i++)
            sb.Append(i).Append(";1;50\n");
        return sb.ToString();
    }
}
