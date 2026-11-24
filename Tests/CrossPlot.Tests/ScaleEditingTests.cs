using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using CrossPlot.Chart;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;

namespace CrossPlot.Tests;

/// <summary>Правка шкалы мышью в контроле (задача T6, история US-2, сценарии 2 и 3).</summary>
public class ScaleEditingTests
{
    private static readonly Color Red = Color.Parse("#FF0000");
    private static readonly Color Blue = Color.Parse("#0000FF");

    /// <summary>Окно 800×600 с графиком из одной точки и заданной цветовой шкалой, уже нарисованное.</summary>
    private static (Window Window, CrossPlotControl Plot) Show(ColorScale scale)
    {
        var plot = new CrossPlotControl { Points = [new PlotPoint(0, 0, 40)], ColorScale = scale };
        var window = new Window { Width = 800, Height = 600, Content = plot };
        window.Show();
        window.CaptureRenderedFrame();
        return (window, plot);
    }

    /// <summary>Щелчок левой кнопкой в точке окна.</summary>
    private static void Click(Window window, Point p)
    {
        window.MouseDown(p, MouseButton.Left);
        window.MouseUp(p, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Все кнопки в открытом окошке опоры: образцы палитры и «Удалить опору».</summary>
    private static IEnumerable<Button> MenuButtons(CrossPlotControl plot) =>
        plot.StopMenuContent!.GetLogicalDescendants().OfType<Button>();

    /// <summary>Нажимает кнопку так, как будто по ней щёлкнули.</summary>
    private static void Press(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Проверяемый сценарий: Перетаскивание опоры сдвигает её и сразу перекрашивает.</summary>
    [AvaloniaFact]
    public void Перетаскивание_опоры_сдвигает_её_и_сразу_перекрашивает()
    {
        var (window, plot) = Show(new ColorScale([new ColorStop(0, Red), new ColorStop(100, Blue)]));
        var bar = plot.ScaleBarArea;
        var start = plot.StopMarkerCenter(1);
        var target = new Point(bar.Left + bar.Width * 0.5, start.Y);

        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(new Point(start.X - 20, start.Y));
        window.MouseMove(target);
        window.MouseUp(target, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(50, plot.ColorScale.Stops[1].Position, 0);
        Assert.Equal(Blue, plot.ColorScale.ColorAt(60)); // правее синей опоры — синий
        Assert.False(plot.IsStopMenuOpen); // перетаскивание палитру не открывает
    }

    /// <summary>Проверяемый сценарий: Щелчок по полосе добавляет опору и открывает палитру выбор цвета применяется.</summary>
    [AvaloniaFact]
    public void Щелчок_по_полосе_добавляет_опору_и_открывает_палитру_выбор_цвета_применяется()
    {
        var (window, plot) = Show(new ColorScale([new ColorStop(0, Red), new ColorStop(100, Blue)]));
        var bar = plot.ScaleBarArea;

        Click(window, new Point(bar.Left + bar.Width * 0.5, bar.Center.Y));

        Assert.Equal(3, plot.ColorScale.Stops.Count);
        Assert.Equal(50, plot.ColorScale.Stops[1].Position, 0);
        Assert.True(plot.IsStopMenuOpen);

        var green = MenuButtons(plot).First(b => b.Background is ISolidColorBrush { Color: var c } && c == Color.Parse("#00C000"));
        Press(green);

        Assert.Equal(Color.Parse("#00C000"), plot.ColorScale.Stops[1].Color);
        Assert.False(plot.IsStopMenuOpen);
    }

    /// <summary>Проверяемый сценарий: Одиннадцатая опора не добавляется пользователь видит причину.</summary>
    [AvaloniaFact]
    public void Одиннадцатая_опора_не_добавляется_пользователь_видит_причину()
    {
        var full = new ColorScale(Enumerable.Range(0, 10).Select(i => new ColorStop(i * 11, Red)));
        var (window, plot) = Show(full);
        var bar = plot.ScaleBarArea;

        Click(window, new Point(bar.Left + bar.Width * 0.95, bar.Center.Y));

        Assert.Equal(10, plot.ColorScale.Stops.Count);
        Assert.StartsWith("Не больше 10 опорных точек", plot.LastScaleMessage);
    }

    /// <summary>Проверяемый сценарий: Щелчок по опоре и Удалить убирает её.</summary>
    [AvaloniaFact]
    public void Щелчок_по_опоре_и_Удалить_убирает_её()
    {
        var (window, plot) = Show(new ColorScale([new ColorStop(0, Red), new ColorStop(100, Blue)]));

        Click(window, plot.StopMarkerCenter(0));
        Assert.True(plot.IsStopMenuOpen);
        Press(MenuButtons(plot).Single(b => Equals(b.Content, "Удалить опору")));

        Assert.Single(plot.ColorScale.Stops);
        Assert.Equal(Blue, plot.ColorScale.ColorAt(0)); // одна опора — сплошной цвет
    }

    /// <summary>Проверяемый сценарий: Последнюю опору удалить нельзя кнопка недоступна.</summary>
    [AvaloniaFact]
    public void Последнюю_опору_удалить_нельзя_кнопка_недоступна()
    {
        var (window, plot) = Show(new ColorScale([new ColorStop(30, Red)]));

        Click(window, plot.StopMarkerCenter(0));

        var remove = MenuButtons(plot).Single(b => Equals(b.Content, "Удалить опору"));
        Assert.False(remove.IsEnabled);
    }
}
