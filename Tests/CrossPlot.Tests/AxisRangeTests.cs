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

    /// <summary>Проверяемый сценарий: Заданный диапазон края ровно как ввели внутри круглые деления.</summary>
    [Fact]
    public void Заданный_диапазон_края_ровно_как_ввели_внутри_круглые_деления()
    {
        var axis = NiceAxis.ForRange(new AxisRange(3, 47.3));

        Assert.Equal([3, 10, 20, 30, 40, 47.3], axis.Ticks());
        Assert.Equal("47,3", axis.Format(47.3, Ru));
        Assert.Equal("10", axis.Format(10, Ru));
    }

    /// <summary>Проверяемый сценарий: Деление слишком близко к краю пропускается.</summary>
    [Fact]
    public void Деление_слишком_близко_к_краю_пропускается()
    {
        // Шаг 10; деление 50 в 0,5 от края 50,5 — подписи слиплись бы.
        var axis = NiceAxis.ForRange(new AxisRange(0, 50.5));

        Assert.Equal([0, 10, 20, 30, 40, 50.5], axis.Ticks());
    }

    /// <summary>Проверяемый сценарий: Ввод числа с запятой или точкой.</summary>
    [Theory]
    [InlineData("12,5", 12.5)]
    [InlineData(" 7.25 ", 7.25)]
    [InlineData("-3", -3)]
    public void Ввод_числа_с_запятой_или_точкой(string text, double expected)
    {
        Assert.True(AxisRange.TryParseValue(text, out var value));
        Assert.Equal(expected, value);
    }

    /// <summary>Проверяемый сценарий: Не число не принимается.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("NaN")]
    public void Не_число_не_принимается(string text)
    {
        Assert.False(AxisRange.TryParseValue(text, out _));
    }

    /// <summary>Проверяемый сценарий: Начало не меньше конца нельзя.</summary>
    [Fact]
    public void Начало_не_меньше_конца_нельзя()
    {
        Assert.Throws<ArgumentException>(() => new AxisRange(5, 5));
    }

    /// <summary>Проверяемый сценарий: Без заданных диапазонов оси подбираются по данным.</summary>
    [AvaloniaFact]
    public void Без_заданных_диапазонов_оси_подбираются_по_данным()
    {
        var plot = new CrossPlotControl { Points = Golden };

        var (x, y) = CrossPlotControl.AxesFor(plot.Points!, plot.XRange, plot.YRange);

        Assert.Equal((0, 3.5, 0.5), (x.Min, x.Max, x.Step));
        Assert.Equal((-1, 2, 0.5), (y.Min, y.Max, y.Step));
    }

    /// <summary>Проверяемый сценарий: Ввод конца оси X меняет только ось X.</summary>
    [AvaloniaFact]
    public void Ввод_конца_оси_X_меняет_только_ось_X()
    {
        var plot = new CrossPlotControl { Points = Golden };

        var error = plot.TryApplyAxisEdit(AxisEnd.XMax, "10");

        Assert.Null(error);
        Assert.Equal(new AxisRange(0, 10), plot.XRange);
        Assert.Null(plot.YRange);
    }

    /// <summary>Проверяемый сценарий: Ввод начала оси Y сохраняет её конец.</summary>
    [AvaloniaFact]
    public void Ввод_начала_оси_Y_сохраняет_её_конец()
    {
        var plot = new CrossPlotControl { Points = Golden };

        Assert.Null(plot.TryApplyAxisEdit(AxisEnd.YMin, "-5,5"));

        Assert.Equal(new AxisRange(-5.5, 2), plot.YRange);
        Assert.Null(plot.XRange);
    }

    /// <summary>Проверяемый сценарий: Ошибки ввода понятным текстом и диапазон не меняется.</summary>
    [AvaloniaFact]
    public void Ошибки_ввода_понятным_текстом_и_диапазон_не_меняется()
    {
        var plot = new CrossPlotControl { Points = Golden };

        Assert.Equal("Введите число, например 12,5", plot.TryApplyAxisEdit(AxisEnd.XMin, "abc"));
        Assert.Equal("Начало оси должно быть меньше конца", plot.TryApplyAxisEdit(AxisEnd.XMin, "5"));
        Assert.Equal("Конец оси должен быть больше начала", plot.TryApplyAxisEdit(AxisEnd.YMax, "-1"));
        Assert.Null(plot.XRange);
        Assert.Null(plot.YRange);
    }

    /// <summary>Проверяемый сценарий: Щелчок по крайней подписи ввод и Enter меняют ось размер графика прежний.</summary>
    [AvaloniaFact]
    public void Щелчок_по_крайней_подписи_ввод_и_Enter_меняют_ось_размер_графика_прежний()
    {
        var plot = new CrossPlotControl { Points = Golden };
        var window = new Window { Width = 800, Height = 600, Content = plot };
        window.Show();
        window.CaptureRenderedFrame();
        var sizeBefore = plot.Bounds.Size;

        var area = plot.EditableLabelArea(AxisEnd.XMax);
        Assert.NotNull(area);
        window.MouseDown(area.Value.Center, MouseButton.Left);
        window.MouseUp(area.Value.Center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.True(plot.IsEditingAxis);

        window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control); // выделить всё введённое
        window.KeyTextInput("12");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();

        Assert.False(plot.IsEditingAxis);
        Assert.Equal(new AxisRange(0, 12), plot.XRange);
        Assert.Null(plot.YRange);
        Assert.Equal(sizeBefore, plot.Bounds.Size);
    }

    /// <summary>Проверяемый сценарий: Esc закрывает поле без изменений.</summary>
    [AvaloniaFact]
    public void Esc_закрывает_поле_без_изменений()
    {
        var plot = new CrossPlotControl { Points = Golden };
        var window = new Window { Width = 800, Height = 600, Content = plot };
        window.Show();
        window.CaptureRenderedFrame();

        var area = plot.EditableLabelArea(AxisEnd.YMin)!.Value;
        window.MouseDown(area.Center, MouseButton.Left);
        window.MouseUp(area.Center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput("7");
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.False(plot.IsEditingAxis);
        Assert.Null(plot.YRange);
    }
}
