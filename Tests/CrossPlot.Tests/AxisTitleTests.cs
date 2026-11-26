using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using CrossPlot.Chart;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;

namespace CrossPlot.Tests;

/// <summary>Названия осей вдоль осей и их правка щелчком.</summary>
public class AxisTitleTests
{
    /// <summary>Окно 800×600 с графиком из двух точек (0; 0) и (10; 10), уже нарисованное.</summary>
    private static (Window Window, CrossPlotControl Plot) Show()
    {
        var plot = new CrossPlotControl { Points = [new PlotPoint(0, 0, 0), new PlotPoint(10, 10, 100)] };
        var window = new Window { Width = 800, Height = 600, Content = plot };
        window.Show();
        window.CaptureRenderedFrame();
        return (window, plot);
    }

    /// <summary>Щёлкает по названию оси, заменяет текст в поле ввода на <paramref name="text"/> и нажимает <paramref name="finish"/> (по умолчанию Enter).</summary>
    private static void EditTitle(Window window, CrossPlotControl plot, AxisTitle axis, string text, PhysicalKey finish = PhysicalKey.Enter)
    {
        var center = plot.EditableTitleArea(axis).Center;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.True(plot.IsEditingAxis);
        window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        window.KeyTextInput(text);
        window.KeyPressQwerty(finish, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
    }

    [AvaloniaFact]
    public void Название_X_под_осью_X_по_центру_название_Y_слева_вертикально()
    {
        // Arrange
        var (window, plot) = Show();

        // Act
        // Ориентацию видно только на длинном названии: однобуквенное «Y» после поворота шире, чем выше.
        plot.XTitle = "Пористость";
        plot.YTitle = "Глубина";
        window.CaptureRenderedFrame();
        var x = plot.EditableTitleArea(AxisTitle.X);
        var y = plot.EditableTitleArea(AxisTitle.Y);
        var plotArea = plot.DataToScreen(0, 0);

        // Assert
        // X — ниже нижнего края графика, по ширине — посередине.
        Assert.True(x.Top > plotArea.Y);
        Assert.InRange(x.Center.X, plot.Bounds.Width * 0.3, plot.Bounds.Width * 0.7);
        Assert.True(x.Width > x.Height); // горизонтально
        // Y — левее левого края графика и вытянуто по вертикали (повёрнуто).
        Assert.True(y.Right < plotArea.X);
        Assert.True(y.Height > y.Width);
    }

    [AvaloniaFact]
    public void Щелчок_по_названию_ввод_и_Enter_меняют_название()
    {
        // Arrange
        var (window, plot) = Show();

        // Act
        EditTitle(window, plot, AxisTitle.X, "Пористость, %");
        EditTitle(window, plot, AxisTitle.Y, "Глубина, м");

        // Assert
        Assert.Equal("Пористость, %", plot.XTitle);
        Assert.Equal("Глубина, м", plot.YTitle);
        Assert.False(plot.IsEditingAxis);
        // Диапазоны осей при этом не трогаются.
        Assert.Null(plot.XRange);
        Assert.Null(plot.YRange);
    }

    [AvaloniaFact]
    public void Длинное_название_вертикальной_оси_по_прежнему_слева_от_графика()
    {
        // Arrange
        var (window, plot) = Show();

        // Act
        EditTitle(window, plot, AxisTitle.Y, "Очень длинное название оси, которое занимает почти всю высоту");

        // Assert
        Assert.True(plot.EditableTitleArea(AxisTitle.Y).Right < plot.DataToScreen(0, 0).X);
    }

    [AvaloniaFact]
    public void Esc_оставляет_прежнее_название()
    {
        // Arrange
        var (window, plot) = Show();

        // Act
        EditTitle(window, plot, AxisTitle.X, "Новое", PhysicalKey.Escape);

        // Assert
        Assert.Equal("X", plot.XTitle);
    }

    [AvaloniaFact]
    public void Пустое_название_возвращает_исходное_слишком_длинное_не_принимается()
    {
        // Arrange
        var plot = new CrossPlotControl { XTitle = "Глубина" };

        // Act
        var emptyTitleError = plot.TryApplyTitleEdit(AxisTitle.X, "   ");
        var titleAfterReset = plot.XTitle;
        var longTitleError = plot.TryApplyTitleEdit(AxisTitle.Y, new string('я', 81));

        // Assert
        Assert.Null(emptyTitleError);
        Assert.Equal("X", titleAfterReset);
        Assert.Equal("Название не длиннее 80 символов", longTitleError);
        Assert.Equal("Y", plot.YTitle);
    }

    [AvaloniaFact]
    public void Крайние_подписи_по_прежнему_правятся()
    {
        // Arrange
        var (window, plot) = Show();
        var area = plot.EditableLabelArea(AxisEnd.XMax)!.Value;

        // Act
        window.MouseDown(area.Center, MouseButton.Left);
        window.MouseUp(area.Center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        window.KeyTextInput("20");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        // Assert
        Assert.Equal(new AxisRange(0, 20), plot.XRange);
        Assert.Equal("X", plot.XTitle);
    }
}
