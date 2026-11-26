using System.Text;
using CrossPlot.Services;
using CrossPlot.ViewModels;

namespace CrossPlot.Tests;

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
