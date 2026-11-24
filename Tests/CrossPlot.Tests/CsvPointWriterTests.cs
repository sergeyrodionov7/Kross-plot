using System.Windows.Input;
using System.Text;
using CrossPlot.Chart;
using CrossPlot.Services;
using CrossPlot.ViewModels;

namespace CrossPlot.Tests;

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

    /// <summary>Проверяемый сценарий: Пример из таблицы краёв выгрузка после пересчёта.</summary>
    [Fact]
    public async Task Пример_из_таблицы_краёв_выгрузка_после_пересчёта()
    {
        // Точка 2 эталона (3,25; −1; 100) пересчитана в (2; 2; 50).
        var text = await Write([new(1.5, 2, 40), new(2, 2, 50), new(0, 0, 0)]);

        Assert.Equal("1.5;2;40\n2;2;50\n0;0;0\n", text.Replace("\r\n", "\n"));
    }

    /// <summary>Проверяемый сценарий: Файл открывается обратно без потерь.</summary>
    [Fact]
    public async Task Файл_открывается_обратно_без_потерь()
    {
        var rnd = new Random(7);
        var points = Enumerable.Range(0, 1000)
            .Select(_ => new PlotPoint(rnd.NextDouble() * 2e6 - 1e6, rnd.NextDouble() * 1e-3, Math.Round(rnd.NextDouble() * 100, 3)))
            .Append(new PlotPoint(-0.1, 1e-300, 100))
            .ToArray();

        using var stream = new MemoryStream();
        await CsvPointWriter.WriteAsync(stream, points);
        stream.Position = 0;
        var back = await CsvPointReader.ReadAsync(stream);

        Assert.Equal(points, back);
    }

    /// <summary>Проверяемый сценарий: Без отметки BOM.</summary>
    [Fact]
    public async Task Без_отметки_BOM()
    {
        using var stream = new MemoryStream();
        await CsvPointWriter.WriteAsync(stream, [new(1, 2, 3)]);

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

    /// <summary>Проверяемый сценарий: Команда выгрузки недоступна без точек и пишет текущие точки.</summary>
    [Fact]
    public async Task Команда_выгрузки_недоступна_без_точек_и_пишет_текущие_точки()
    {
        var dialogs = new MemoryDialogs();
        var vm = new MainViewModel(dialogs);
        Assert.False(((ICommand)vm.ExportCsvCommand).CanExecute(null));

        await vm.LoadPointsAsync([new(1.5, 2, 40), new(0, 0, 0)]);
        Assert.True(((ICommand)vm.ExportCsvCommand).CanExecute(null));
        await vm.ExportCsvCommand.Execute();

        Assert.Equal("1.5;2;40\n0;0;0\n", Encoding.UTF8.GetString(dialogs.Saved.ToArray()).Replace("\r\n", "\n"));
        Assert.Equal("Выгружено точек — 2", vm.Status);
    }
}
