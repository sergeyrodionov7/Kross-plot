using System.Reactive.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using CrossPlot.Services;
using CrossPlot.ViewModels;
using CrossPlot.Views;

namespace CrossPlot.Headless.Tests;

public class FileDialogTests
{
    /// <summary>Проверяет отмену открытия CSV через кнопки главного окна и модального диалога.</summary>
    [AvaloniaFact]
    public async Task Отмена_открытия_CSV_через_интерфейс_оставляет_обе_работы_активными()
    {
        // Arrange
        var window = new MainWindow();
        var dialogs = new ImportDialogs(window);
        await using var model = new MainViewModel(dialogs);
        await model.LoadPointsAsync([new(1, 1, 10), new(2, 2, 20)]);
        // Первый пакет выполняется сразу, а следующий не успеет начаться до проверки.
        model.AddSlot.BatchCount = model.RemoveSlot.BatchCount = "2";
        model.AddSlot.BatchSize = model.RemoveSlot.BatchSize = "1";
        model.AddSlot.DelayMs = model.RemoveSlot.DelayMs = "60000";
        window.DataContext = model;
        window.Show();

        // Act
        ClickButton(window, "Добавить");
        ClickButton(window, "Удалить");
        Assert.True(model.AddSlot.IsRunning);
        Assert.True(model.RemoveSlot.IsRunning);
        var pointsBefore = model.Chart.Points;
        var valuesBefore = pointsBefore.ToArray();

        ClickButton(window, "Открыть CSV");
        var dialog = Assert.Single(window.OwnedWindows);
        Assert.True(dialog.IsDialog);
        Assert.True(dialog.IsVisible);

        // Дожидаемся, пока обработчик открытия CSV обработает отказ и завершится.
        var openingFinished = model.OpenCsvCommand.IsExecuting.FirstAsync(running => !running).ToTask();
        ClickButton(dialog, "Отмена");

        // Assert
        Assert.False(dialog.IsVisible);
        Assert.Empty(window.OwnedWindows);
        Assert.Equal(0, dialogs.FileSelections);

        await openingFinished.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(model.AddSlot.IsRunning);
        Assert.True(model.RemoveSlot.IsRunning);
        Assert.Same(pointsBefore, model.Chart.Points);
        Assert.Equal(valuesBefore, model.Chart.Points.ToArray());
    }

    /// <summary>Проверяет обе кнопки настоящего окна подтверждения перед загрузкой CSV.</summary>
    [AvaloniaTheory]
    [InlineData("Остановить и открыть", true)]
    [InlineData("Отмена", false)]
    public async Task Модальное_окно_возвращает_решение_пользователя(string buttonText, bool expected)
    {
        // Arrange
        var owner = new Window { Width = 800, Height = 600 };
        owner.Show();
        var dialogs = new AvaloniaFileDialogService(owner);

        // Act / Assert: решение ожидается, пока у главного окна открыт диалог.
        var confirmation = dialogs.ConfirmStopJobsAsync();
        var dialog = Assert.Single(owner.OwnedWindows);
        Assert.True(dialog.IsVisible);
        Assert.True(dialog.IsDialog);
        Assert.False(confirmation.IsCompleted);

        ClickButton(dialog, buttonText);

        Assert.Equal(expected, await confirmation.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.False(dialog.IsVisible);
        Assert.Empty(owner.OwnedWindows);
    }

    /// <summary>Выполняет щелчок мышью по центру кнопки после расчёта разметки окна.</summary>
    private static void ClickButton(Window window, string text)
    {
        using var frame = window.CaptureRenderedFrame();
        var button = Assert.Single(window.GetLogicalDescendants().OfType<Button>(), b => Equals(b.Content, text));
        var position = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window);
        Assert.NotNull(position);
        window.MouseDown(position.Value, MouseButton.Left);
        window.MouseUp(position.Value, MouseButton.Left);
    }

    /// <summary>Показывает настоящее подтверждение Avalonia и учитывает обращения к системному выбору файла.</summary>
    private sealed class ImportDialogs(Window owner) : IFileDialogService
    {
        private readonly AvaloniaFileDialogService _dialogs = new(owner);

        public int FileSelections { get; private set; }

        public Task<bool> ConfirmStopJobsAsync() => _dialogs.ConfirmStopJobsAsync();

        public Task<Stream?> OpenCsvAsync()
        {
            FileSelections++;
            return Task.FromResult<Stream?>(null);
        }

        public Task<Stream?> SaveCsvAsync() => Task.FromResult<Stream?>(null);
    }
}
