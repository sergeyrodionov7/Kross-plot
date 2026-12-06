using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using CrossPlot.Services;
using CrossPlot.Chart;
using Avalonia.Threading;
using CrossPlot.UiTestScenarios;
using CrossPlot.ViewModels;
using CrossPlot.Views;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;

namespace CrossPlot.Headless.Tests;

public sealed class ChartInteractionTests
{
    /// <summary>Рисует тот же полигон, что и тест FlaUI, и сверяет текст ячеек правой панели.</summary>
    [AvaloniaFact]
    [Trait("Scenario", "Polygon")]
    public Task Полигон_оставляет_в_правой_панели_только_свои_точки() =>
        WithLoadedWindowAsync(async window =>
        {
            // Arrange
            var mode = FindById<ToggleButton>(window, "PolygonMode");
            var chart = FindById<CrossPlotControl>(window, "PointChart");
            var list = FindById<ListBox>(window, "PointRows");
            var title = FindById<TextBlock>(window, "PointPanelTitle");

            // Act
            Click(window, mode, 0.5, 0.5);
            foreach (var (x, y) in PolygonSelectionScenario.Vertices)
                Click(window, chart, x, y);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await WaitForTitleAsync(title, PolygonSelectionScenario.SelectedTitle);
            window.UpdateLayout();

            // Assert
            Assert.True(mode.IsChecked);
            Assert.Equal(PolygonSelectionScenario.ExpectedRows.Count, list.ItemCount);
            // Читаем видимые TextBlock из шаблона, чтобы проверить привязки и форматирование.
            var rows = Enumerable.Range(0, list.ItemCount).Select(index =>
                ReadRow(Assert.IsType<ListBoxItem>(list.ContainerFromIndex(index)))).ToArray();
            Assert.Equal(PolygonSelectionScenario.ExpectedRows, rows);
        });

    /// <summary>Приближает график, меняя четыре крайние подписи мышью и клавиатурой.</summary>
    [AvaloniaFact]
    [Trait("Scenario", "AxisZoom")]
    public Task Приближение_через_крайние_значения_осей() =>
        WithLoadedWindowAsync(window =>
        {
            // Arrange
            var chart = FindById<CrossPlotControl>(window, "PointChart");
            var labels = ControlAutomationPeer.CreatePeerForElement(chart).GetChildren();

            // Act
            foreach (var (end, before, after) in AxisZoomScenario.Edits)
                EditAxisLabel(window, FindAxisLabel(labels, end), before, after);

            // Assert
            Assert.Equal(new AxisRange(20, 80), chart.XRange);
            Assert.Equal(new AxisRange(25, 75), chart.YRange);
            Assert.All(AxisZoomScenario.Edits, edit =>
                Assert.Equal(edit.After, FindAxisLabel(labels, edit.End).GetName()));
            return Task.CompletedTask;
        });

    /// <summary>Щёлкает по подписи из последнего кадра и применяет новое значение Enter.</summary>
    private static void EditAxisLabel(MainWindow window, AutomationPeer label, string before, string after)
    {
        Assert.Equal(before, label.GetName());
        var point = label.GetBoundingRectangle().Center;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);

        var editor = FindById<TextBox>(window, "AxisEditor");
        Assert.True(editor.IsFocused);
        window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        window.KeyTextInput(after);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Dispose();
        Assert.False(editor.IsVisible);
    }

    /// <summary>Находит подпись по тому же идентификатору, который использует FlaUI.</summary>
    private static AutomationPeer FindAxisLabel(IEnumerable<AutomationPeer> labels, string end) =>
        labels.Single(label => label.GetAutomationId() == $"Axis{end}");

    /// <summary>Загружает общий CSV штатным методом и освобождает окно после проверки.</summary>
    private static async Task WithLoadedWindowAsync(Func<MainWindow, Task> check)
    {
        await using var model = new MainViewModel(new NullFileDialogService());
        var window = new MainWindow { Width = 1000, Height = 700, DataContext = model };
        try
        {
            window.Show();
            await model.LoadFileAsync(PolygonSelectionScenario.CsvPath);
            await WaitForTitleAsync(FindById<TextBlock>(window, "PointPanelTitle"), PolygonSelectionScenario.InitialTitle);
            // Первый кадр подготавливает геометрию графика для щелчков.
            window.CaptureRenderedFrame()?.Dispose();
            await check(window);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Ждёт, пока фоновый расчёт опубликует обновлённый заголовок в UI.</summary>
    private static async Task WaitForTitleAsync(TextBlock title, string expected)
    {
        var started = Stopwatch.StartNew();
        while (title.Text != expected && started.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(20);
        Assert.Equal(expected, title.Text);
    }

    /// <summary>Преобразует доли ширины и высоты контрола в координаты тестового окна.</summary>
    private static void Click(Window window, Control control, double x, double y)
    {
        var point = control.TranslatePoint(new Point(control.Bounds.Width * x, control.Bounds.Height * y), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }

    /// <summary>Находит контрол с заданным AutomationId в логическом дереве окна.</summary>
    private static T FindById<T>(MainWindow window, string id) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(control => AutomationProperties.GetAutomationId(control) == id);

    /// <summary>Считывает пять ячеек из визуального дерева одной строки списка.</summary>
    private static PointRow ReadRow(ListBoxItem row)
    {
        var cells = row.GetVisualDescendants().OfType<TextBlock>().ToArray();
        string Text(string id) => cells.Single(cell => AutomationProperties.GetAutomationId(cell) == id).Text!;
        return new PointRow(Text("PointNumber"), Text("PointX"), Text("PointY"), Text("PointC"), Text("PointPolygon"));
    }
}