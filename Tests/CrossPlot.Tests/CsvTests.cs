using System.Text;
using System.Windows.Input;
using CrossPlot.Chart;
using CrossPlot.Services;
using CrossPlot.ViewModels;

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

/// <summary>Выгрузка точек в CSV (задача T4, история US-1, сценарий 3).</summary>
public class CsvPointWriterTests
{
    /// <summary>Выгружает точки в память и возвращает получившийся текст.</summary>
    private static async Task<string> Write(IReadOnlyList<PlotPoint> points)
    {
        using var stream = new MemoryStream();
        await CsvPointWriter.WriteAsync(stream, points);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    [Fact]
    public async Task Пример_из_таблицы_краёв_выгрузка_после_пересчёта()
    {
        // Arrange
        // Точка 2 эталона (3,25; −1; 100) пересчитана в (2; 2; 50).

        // Act
        var text = await Write([new(1.5, 2, 40), new(2, 2, 50), new(0, 0, 0)]);

        // Assert
        Assert.Equal("1.5;2;40\n2;2;50\n0;0;0\n", text.Replace("\r\n", "\n"));
    }

    [Fact]
    public async Task Файл_открывается_обратно_без_потерь()
    {
        // Arrange
        var rnd = new Random(7);
        var points = Enumerable.Range(0, 1000)
            .Select(_ => new PlotPoint(rnd.NextDouble() * 2e6 - 1e6, rnd.NextDouble() * 1e-3, Math.Round(rnd.NextDouble() * 100, 3)))
            .Append(new PlotPoint(-0.1, 1e-300, 100))
            .ToArray();

        using var stream = new MemoryStream();

        // Act
        await CsvPointWriter.WriteAsync(stream, points);
        stream.Position = 0;
        var back = await CsvPointReader.ReadAsync(stream);

        // Assert
        Assert.Equal(points, back);
    }

    [Fact]
    public async Task Без_отметки_BOM()
    {
        // Arrange
        using var stream = new MemoryStream();

        // Act
        await CsvPointWriter.WriteAsync(stream, [new(1, 2, 3)]);

        // Assert
        Assert.NotEqual(0xEF, stream.ToArray()[0]);
    }

    /// <summary>Диалог-заглушка сохранения: пишет в память и отдаёт написанное.</summary>
    private sealed class MemoryDialogs : IFileDialogService
    {
        /// <summary>Сюда попадает всё, что «сохранили в файл».</summary>
        public MemoryStream Saved { get; } = new();

        /// <summary>Открытие в этих тестах не нужно: как будто диалог закрыли.</summary>
        public Task<Stream?> OpenCsvAsync() => Task.FromResult<Stream?>(null);

        /// <summary>«Пользователь выбрал файл»: запись идёт в <see cref="Saved"/>.</summary>
        public Task<Stream?> SaveCsvAsync() => Task.FromResult<Stream?>(new NonClosingStream(Saved));
    }

    /// <summary>Поток, который при закрытии не теряет содержимое — чтобы тест прочитал записанное.</summary>
    private sealed class NonClosingStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        /// <summary>Остальные члены просто передают вызов внутреннему потоку; закрытие (Dispose) не передаётся.</summary>
        public override void Flush() => inner.Flush();
        /// <summary>Передаёт чтение внутреннему потоку; обёртка сохраняет его данные после выгрузки.</summary>
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        /// <summary>Передаёт изменение позиции внутреннему потоку.</summary>
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        /// <summary>Передаёт изменение длины внутреннему потоку.</summary>
        public override void SetLength(long value) => inner.SetLength(value);
        /// <summary>Передаёт запись во внутренний поток, который тест затем прочитает.</summary>
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }

    [Fact]
    public async Task Команда_выгрузки_недоступна_без_точек_и_пишет_текущие_точки()
    {
        // Arrange
        var dialogs = new MemoryDialogs();
        var vm = new MainViewModel(dialogs);
        var canExportWithoutPoints = ((ICommand)vm.ExportCsvCommand).CanExecute(null);

        // Act
        await vm.LoadPointsAsync([new(1.5, 2, 40), new(0, 0, 0)]);
        var canExportWithPoints = ((ICommand)vm.ExportCsvCommand).CanExecute(null);
        await vm.ExportCsvCommand.Execute();

        // Assert
        Assert.False(canExportWithoutPoints);
        Assert.True(canExportWithPoints);
        Assert.Equal("1.5;2;40\n0;0;0\n", Encoding.UTF8.GetString(dialogs.Saved.ToArray()).Replace("\r\n", "\n"));
        Assert.Equal("Выгружено точек — 2", vm.Status);
    }
}

/// <summary>Проверки главной модели: при ошибке в файле график не меняется (US-1, сценарий 2).</summary>
public class MainViewModelTests
{
    /// <summary>Диалог-заглушка: «пользователь выбрал» заранее заданный текст CSV.</summary>
    private sealed class FakeDialogs(string csv) : IFileDialogService
    {
        /// <summary>Отдаёт заданный текст CSV как открытый файл.</summary>
        public Task<Stream?> OpenCsvAsync() => Task.FromResult<Stream?>(new MemoryStream(Encoding.UTF8.GetBytes(csv)));

        /// <summary>Сохранение в этих тестах не нужно: как будто диалог закрыли.</summary>
        public Task<Stream?> SaveCsvAsync() => Task.FromResult<Stream?>(null);
    }

    [Fact]
    public async Task Ошибка_в_файле_не_меняет_точки_и_показывает_сообщение()
    {
        // Arrange
        var good = new MainViewModel(new FakeDialogs("1;2;3\n4;5;6\n"));
        await good.OpenCsvCommand.Execute();
        var before = good.Chart.Points;

        var vm = new MainViewModel(new FakeDialogs("1;2;3\na;5;6\n"));
        await vm.LoadPointsAsync(before);
        before = vm.Chart.Points;

        // Act
        await vm.OpenCsvCommand.Execute();

        // Assert
        Assert.Same(before, vm.Chart.Points);
        Assert.StartsWith("Строка 2: X не число", vm.Status);
    }

    [Fact]
    public async Task Удачная_загрузка_показывает_число_точек()
    {
        // Arrange
        var vm = new MainViewModel(new FakeDialogs("1;2;3\n4;5;6\n"));

        // Act
        await vm.OpenCsvCommand.Execute();

        // Assert
        Assert.Equal(2, vm.Chart.Points.Count);
        Assert.Equal("файл: загружено точек — 2", vm.Status);
    }

    [Fact]
    public async Task Новые_данные_сбрасывают_заданные_диапазоны_осей()
    {
        // Arrange
        var vm = new MainViewModel(new FakeDialogs("1;2;3\n4;5;6\n"))
        {
            Chart = { XRange = new Chart.AxisRange(0, 100), YRange = new Chart.AxisRange(-1, 1) },
        };

        // Act
        await vm.OpenCsvCommand.Execute();

        // Assert
        Assert.Null(vm.Chart.XRange);
        Assert.Null(vm.Chart.YRange);
    }
}
