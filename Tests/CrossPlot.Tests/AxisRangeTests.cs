using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using CrossPlot.Chart;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;

namespace CrossPlot.Tests;

/// <summary>Проверки диапазонов осей и ввода крайней подписи (задача T7, история US-3, сценарии 1 и 2).</summary>
public class AxisRangeTests
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    private static readonly PlotPoint[] Golden = [new(1.5, 2, 40), new(3.25, -1, 100), new(0, 0, 0)];

    [Fact]
    public void Заданный_диапазон_края_ровно_как_ввели_внутри_круглые_деления()
    {
        // Arrange
        var range = new AxisRange(3, 47.3);

        // Act
        var axis = NiceAxis.ForRange(range);

        // Assert
        Assert.Equal([3, 10, 20, 30, 40, 47.3], axis.Ticks());
        Assert.Equal("47,3", axis.Format(47.3, Ru));
        Assert.Equal("10", axis.Format(10, Ru));
    }

    [Fact]
    public void Деление_слишком_близко_к_краю_пропускается()
    {
        // Arrange
        var range = new AxisRange(0, 50.5);

        // Act
        // Шаг 10; деление 50 в 0,5 от края 50,5 — подписи слиплись бы.
        var axis = NiceAxis.ForRange(range);

        // Assert
        Assert.Equal([0, 10, 20, 30, 40, 50.5], axis.Ticks());
    }

    [Theory]
    [InlineData("12,5", 12.5)]
    [InlineData(" 7.25 ", 7.25)]
    [InlineData("-3", -3)]
    public void Ввод_числа_с_запятой_или_точкой(string text, double expected)
    {
        // Arrange
        // Строка и ожидаемое число заданы в InlineData.

        // Act
        var parsed = AxisRange.TryParseValue(text, out var value);

        // Assert
        Assert.True(parsed);
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("NaN")]
    public void Не_число_не_принимается(string text)
    {
        // Arrange
        // Некорректная строка задана в InlineData.

        // Act
        var parsed = AxisRange.TryParseValue(text, out _);

        // Assert
        Assert.False(parsed);
    }

    [Fact]
    public void Начало_не_меньше_конца_нельзя()
    {
        // Arrange
        const double start = 5;
        const double end = 5;

        // Act
        var error = Record.Exception(() => { _ = new AxisRange(start, end); });

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [AvaloniaFact]
    public void Без_заданных_диапазонов_оси_подбираются_по_данным()
    {
        // Arrange
        var plot = new CrossPlotControl { Points = Golden };

        // Act
        var (x, y) = CrossPlotControl.AxesFor(plot.Points!, plot.XRange, plot.YRange);

        // Assert
        Assert.Equal((0, 3.5, 0.5), (x.Min, x.Max, x.Step));
        Assert.Equal((-1, 2, 0.5), (y.Min, y.Max, y.Step));
    }

    [AvaloniaFact]
    public void Ввод_конца_оси_X_меняет_только_ось_X()
    {
        // Arrange
        var plot = new CrossPlotControl { Points = Golden };

        // Act
        var error = plot.TryApplyAxisEdit(AxisEnd.XMax, "10");

        // Assert
        Assert.Null(error);
        Assert.Equal(new AxisRange(0, 10), plot.XRange);
        Assert.Null(plot.YRange);
    }

    [AvaloniaFact]
    public void Ввод_начала_оси_Y_сохраняет_её_конец()
    {
        // Arrange
        var plot = new CrossPlotControl { Points = Golden };

        // Act
        var error = plot.TryApplyAxisEdit(AxisEnd.YMin, "-5,5");

        // Assert
        Assert.Null(error);

        Assert.Equal(new AxisRange(-5.5, 2), plot.YRange);
        Assert.Null(plot.XRange);
    }

    [AvaloniaFact]
    public void Ошибки_ввода_понятным_текстом_и_диапазон_не_меняется()
    {
        // Arrange
        var plot = new CrossPlotControl { Points = Golden };

        // Act
        var invalidNumber = plot.TryApplyAxisEdit(AxisEnd.XMin, "abc");
        var invalidStart = plot.TryApplyAxisEdit(AxisEnd.XMin, "5");
        var invalidEnd = plot.TryApplyAxisEdit(AxisEnd.YMax, "-1");

        // Assert
        Assert.Equal("Введите число, например 12,5", invalidNumber);
        Assert.Equal("Начало оси должно быть меньше конца", invalidStart);
        Assert.Equal("Конец оси должен быть больше начала", invalidEnd);
        Assert.Null(plot.XRange);
        Assert.Null(plot.YRange);
    }

    [AvaloniaFact]
    public void Щелчок_по_крайней_подписи_ввод_и_Enter_меняют_ось_размер_графика_прежний()
    {
        // Arrange
        var plot = new CrossPlotControl { Points = Golden };
        var window = new Window { Width = 800, Height = 600, Content = plot };
        window.Show();
        window.CaptureRenderedFrame();
        var sizeBefore = plot.Bounds.Size;

        var area = plot.EditableLabelArea(AxisEnd.XMax);
        var center = Assert.IsType<Rect>(area).Center;

        // Act
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        var openedEditor = plot.IsEditingAxis;

        window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control); // выделить всё введённое
        window.KeyTextInput("12");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();

        // Assert
        Assert.True(openedEditor);
        Assert.False(plot.IsEditingAxis);
        Assert.Equal(new AxisRange(0, 12), plot.XRange);
        Assert.Null(plot.YRange);
        Assert.Equal(sizeBefore, plot.Bounds.Size);
    }

    [AvaloniaFact]
    public void Esc_закрывает_поле_без_изменений()
    {
        // Arrange
        var plot = new CrossPlotControl { Points = Golden };
        var window = new Window { Width = 800, Height = 600, Content = plot };
        window.Show();
        window.CaptureRenderedFrame();

        var area = plot.EditableLabelArea(AxisEnd.YMin)!.Value;

        // Act
        window.MouseDown(area.Center, MouseButton.Left);
        window.MouseUp(area.Center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput("7");
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        // Assert
        Assert.False(plot.IsEditingAxis);
        Assert.Null(plot.YRange);
    }
}
