using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using CrossPlot.Chart;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;
using CrossPlot.ViewModels;

namespace CrossPlot.Tests;

/// <summary>Зум прямоугольником (задача T8, история US-3, сценарий 3).</summary>
public class ZoomTests
{
    // Оси по данным: X 0…10 (шаг 2), Y 0…10.
    private static readonly PlotPoint[] Points = [new(0, 0, 0), new(10, 10, 100), new(5, 5, 50)];

    /// <summary>Окно 800×600 с графиком в заданном режиме мыши, уже нарисованное.</summary>
    private static (Window Window, CrossPlotControl Plot) Show(CrossPlotMode mode)
    {
        var plot = new CrossPlotControl { Points = Points, Mode = mode };
        var window = new Window { Width = 800, Height = 600, Content = plot };
        window.Show();
        window.CaptureRenderedFrame();
        return (window, plot);
    }

    /// <summary>Протягивает мышь с зажатой левой кнопкой от <paramref name="from"/> до <paramref name="to"/>; release = false — кнопку не отпускать.</summary>
    private static void Drag(Window window, Point from, Point to, bool release = true)
    {
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2));
        window.MouseMove(to);
        if (release)
            window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Проверяемый сценарий: Выделенный прямоугольник становится диапазонами обеих осей размер прежний.</summary>
    [AvaloniaFact]
    public void Выделенный_прямоугольник_становится_диапазонами_обеих_осей_размер_прежний()
    {
        var (window, plot) = Show(CrossPlotMode.Zoom);
        var size = plot.Bounds.Size;

        Drag(window, plot.DataToScreen(2, 8), plot.DataToScreen(6, 4));

        Assert.Equal(2, plot.XRange!.Value.Min, 6);
        Assert.Equal(6, plot.XRange!.Value.Max, 6);
        Assert.Equal(4, plot.YRange!.Value.Min, 6);
        Assert.Equal(8, plot.YRange!.Value.Max, 6);
        Assert.Equal(size, plot.Bounds.Size);
    }

    /// <summary>Проверяемый сценарий: Протяжка в обратную сторону даёт тот же диапазон.</summary>
    [AvaloniaFact]
    public void Протяжка_в_обратную_сторону_даёт_тот_же_диапазон()
    {
        var (window, plot) = Show(CrossPlotMode.Zoom);

        Drag(window, plot.DataToScreen(6, 4), plot.DataToScreen(2, 8));

        Assert.Equal(2, plot.XRange!.Value.Min, 6);
        Assert.Equal(8, plot.YRange!.Value.Max, 6);
    }

    /// <summary>Проверяемый сценарий: Случайный щелчок не меняет оси.</summary>
    [AvaloniaFact]
    public void Случайный_щелчок_не_меняет_оси()
    {
        var (window, plot) = Show(CrossPlotMode.Zoom);
        var p = plot.DataToScreen(5, 5);

        Drag(window, p, new Point(p.X + 2, p.Y + 2));

        Assert.Null(plot.XRange);
        Assert.Null(plot.YRange);
    }

    /// <summary>Проверяемый сценарий: Esc во время протяжки отменяет зум.</summary>
    [AvaloniaFact]
    public void Esc_во_время_протяжки_отменяет_зум()
    {
        var (window, plot) = Show(CrossPlotMode.Zoom);
        var to = plot.DataToScreen(6, 4);

        Drag(window, plot.DataToScreen(2, 8), to, release: false);
        Assert.True(plot.IsZoomSelecting);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.False(plot.IsZoomSelecting);
        Assert.Null(plot.XRange);
    }

    /// <summary>Проверяемый сценарий: В обычном режиме протяжка ничего не масштабирует.</summary>
    [AvaloniaFact]
    public void В_обычном_режиме_протяжка_ничего_не_масштабирует()
    {
        var (window, plot) = Show(CrossPlotMode.Normal);

        Drag(window, plot.DataToScreen(2, 8), plot.DataToScreen(6, 4));

        Assert.Null(plot.XRange);
    }

    /// <summary>Проверяемый сценарий: Сброс масштаба возвращает оси к данным.</summary>
    [Fact]
    public async Task Сброс_масштаба_возвращает_оси_к_данным()
    {
        var vm = new MainViewModel { Chart = { XRange = new AxisRange(2, 6), YRange = new AxisRange(4, 8) }, IsZoomMode = true };

        await vm.ResetZoomCommand.Execute();

        Assert.Null(vm.Chart.XRange);
        Assert.Null(vm.Chart.YRange);
        Assert.Equal(CrossPlotMode.Zoom, vm.Chart.Mode); // режим зума остаётся включённым
    }
}
