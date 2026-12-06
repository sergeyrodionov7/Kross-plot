using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using CrossPlot.Chart;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;

namespace CrossPlot.Headless.Tests;

/// <summary>Проверяет ввод диапазонов осей в контроле Avalonia.</summary>
public class AxisRangeTests
{
    private static readonly PlotPoint[] Golden = [new(1.5, 2, 40), new(3.25, -1, 100), new(0, 0, 0)];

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

/// <summary>Проверяет жесты масштабирования графика в Avalonia.</summary>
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

    [AvaloniaFact]
    public void Выделенный_прямоугольник_становится_диапазонами_обеих_осей_размер_прежний()
    {
        // Arrange
        var (window, plot) = Show(CrossPlotMode.Zoom);
        var size = plot.Bounds.Size;

        // Act
        Drag(window, plot.DataToScreen(2, 8), plot.DataToScreen(6, 4));

        // Assert
        Assert.Equal(2, plot.XRange!.Value.Min, 6);
        Assert.Equal(6, plot.XRange!.Value.Max, 6);
        Assert.Equal(4, plot.YRange!.Value.Min, 6);
        Assert.Equal(8, plot.YRange!.Value.Max, 6);
        Assert.Equal(size, plot.Bounds.Size);
    }

    [AvaloniaFact]
    public void Протяжка_в_обратную_сторону_даёт_тот_же_диапазон()
    {
        // Arrange
        var (window, plot) = Show(CrossPlotMode.Zoom);

        // Act
        Drag(window, plot.DataToScreen(6, 4), plot.DataToScreen(2, 8));

        // Assert
        Assert.Equal(2, plot.XRange!.Value.Min, 6);
        Assert.Equal(8, plot.YRange!.Value.Max, 6);
    }

    [AvaloniaFact]
    public void Случайный_щелчок_не_меняет_оси()
    {
        // Arrange
        var (window, plot) = Show(CrossPlotMode.Zoom);
        var p = plot.DataToScreen(5, 5);

        // Act
        Drag(window, p, new Point(p.X + 2, p.Y + 2));

        // Assert
        Assert.Null(plot.XRange);
        Assert.Null(plot.YRange);
    }

    [AvaloniaFact]
    public void Esc_во_время_протяжки_отменяет_зум()
    {
        // Arrange
        var (window, plot) = Show(CrossPlotMode.Zoom);
        var to = plot.DataToScreen(6, 4);

        Drag(window, plot.DataToScreen(2, 8), to, release: false);
        var selectedBeforeEscape = plot.IsZoomSelecting;

        // Act
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        // Assert
        Assert.True(selectedBeforeEscape);
        Assert.False(plot.IsZoomSelecting);
        Assert.Null(plot.XRange);
    }

    [AvaloniaFact]
    public void В_обычном_режиме_протяжка_ничего_не_масштабирует()
    {
        // Arrange
        var (window, plot) = Show(CrossPlotMode.Normal);

        // Act
        Drag(window, plot.DataToScreen(2, 8), plot.DataToScreen(6, 4));

        // Assert
        Assert.Null(plot.XRange);
    }
}
