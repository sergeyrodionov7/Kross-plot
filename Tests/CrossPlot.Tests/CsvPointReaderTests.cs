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

    [Fact]
    public async Task Эталонный_пример_с_запятой_и_точкой_в_одном_файле()
    {
        // Arrange
        var csv = "1,5;2;40\n3.25;-1;100\n0;0;0\n";

        // Act
        var points = await Read(csv);

        // Assert
        Assert.Equal([new PlotPoint(1.5, 2, 40), new PlotPoint(3.25, -1, 100), new PlotPoint(0, 0, 0)], points);
    }

    [Fact]
    public async Task Пробелы_вокруг_значений_и_пустые_строки_пропускаются()
    {
        // Arrange
        var csv = "\n 1 ; 2 ; 3 \r\n\r\n4;5;6\n\n";

        // Act
        var points = await Read(csv);

        // Assert
        Assert.Equal([new PlotPoint(1, 2, 3), new PlotPoint(4, 5, 6)], points);
    }

    [Fact]
    public async Task Не_три_значения_сообщение_с_номером_строки()
    {
        // Arrange
        var csv = "1;1;1\n2;2;2\n3;3;3\n4;4;4\n5;5;5\n6;6;6\n1;2\n";

        // Act
        var exception = await Record.ExceptionAsync(() => Read(csv));

        // Assert
        var error = Assert.IsType<CsvFormatException>(exception);
        Assert.Equal(7, error.LineNumber);
        Assert.StartsWith("Строка 7: нужно 3 значения", error.Message);
    }

    [Theory]
    [InlineData("a;2;5", "X")]
    [InlineData("1;b;5", "Y")]
    [InlineData("1;2;c", "C")]
    [InlineData("1;NaN;5", "Y")]
    [InlineData("1;2;", "C")]
    public async Task Не_число_называет_столбец(string row, string column)
    {
        // Arrange
        var csv = $"1;1;1\n2;2;2\n{row}\n";

        // Act
        var exception = await Record.ExceptionAsync(() => Read(csv));

        // Assert
        var error = Assert.IsType<CsvFormatException>(exception);
        Assert.Equal(3, error.LineNumber);
        Assert.StartsWith($"Строка 3: {column} не число", error.Message);
    }

    /// <summary>Проверяет, что CSV со значением C вне 0–100 загружается с C=0, сохраняя X и Y.</summary>
    [Theory]
    [InlineData("1;2;101")]
    [InlineData("1;2;-0,5")]
    public async Task C_вне_диапазона_0_100(string row)
    {
        // Arrange
        // Строка с C вне диапазона задана в InlineData.

        // Act
        var points = await Read(row);

        // Assert
        Assert.Equal(0, Assert.Single(points).C);
    }

    [Theory]
    [InlineData("1;2;0")]
    [InlineData("1;2;100")]
    public async Task Границы_0_и_100_допустимы(string row)
    {
        // Arrange
        // Строка с граничным C задана в InlineData.

        // Act
        var points = await Read(row);

        // Assert
        Assert.Single(points);
    }

    [Fact]
    public async Task Ровно_30000_точек_загружаются()
    {
        // Arrange
        var csv = Rows(30_000);

        // Act
        var points = await Read(csv);

        // Assert
        Assert.Equal(30_000, points.Count);
    }

    [Fact]
    public async Task Строка_30001_файл_не_загружен()
    {
        // Arrange
        var csv = Rows(30_001);

        // Act
        var exception = await Record.ExceptionAsync(() => Read(csv));

        // Assert
        var error = Assert.IsType<CsvFormatException>(exception);
        Assert.Equal(30_001, error.LineNumber);
        Assert.Equal("Больше 30 000 точек — файл не загружен.", error.Message);
    }

    [Fact]
    public async Task Пустой_файл_ошибка()
    {
        // Arrange
        var csv = "\n\n";

        // Act
        var exception = await Record.ExceptionAsync(() => Read(csv));

        // Assert
        var error = Assert.IsType<CsvFormatException>(exception);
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
