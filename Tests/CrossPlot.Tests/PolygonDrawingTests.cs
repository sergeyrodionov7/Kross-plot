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
using CrossPlot.ViewModels;

namespace CrossPlot.Tests;

/// <summary>Рисование и удаление полигонов в контроле (задача T10, история US-4, сценарии 1, 2 и 4).</summary>
public class PolygonDrawingTests
{
    // Оси по данным 0…10 по обеим осям — удобно ставить вершины в «круглых» местах.
    private static readonly PlotPoint[] Points = [new(0, 0, 0), new(10, 10, 100), new(2, 2, 40), new(4, 2, 55)];

    /// <summary>Окно 800×600 с графиком в режиме рисования полигона (цвет — бирюзовый), уже нарисованное.</summary>
    private static (Window Window, CrossPlotControl Plot) Show()
    {
        var plot = new CrossPlotControl { Points = Points, Mode = CrossPlotMode.Polygon, PolygonColor = Colors.Teal };
        var window = new Window { Width = 800, Height = 600, Content = plot };
        window.Show();
        window.CaptureRenderedFrame();
        return (window, plot);
    }

    /// <summary>Щелчок мышью в точке данных (<paramref name="x"/>; <paramref name="y"/>); по умолчанию левой кнопкой.</summary>
    private static void Click(Window window, CrossPlotControl plot, double x, double y, MouseButton button = MouseButton.Left)
    {
        var p = plot.DataToScreen(x, y);
        window.MouseDown(p, button);
        window.MouseUp(p, button);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Нажимает и отпускает клавишу на окне.</summary>
    private static void Key(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Рисует квадрат 0…4 × 0…4 щелчками и замыкает его клавишей Enter — получается полигон A.</summary>
    private static void DrawSquareA(Window window, CrossPlotControl plot)
    {
        Click(window, plot, 0, 0);
        Click(window, plot, 4, 0);
        Click(window, plot, 4, 4);
        Click(window, plot, 0, 4);
        Key(window, PhysicalKey.Enter);
    }

    /// <summary>Проверяемый сценарий: Щелчки ставят вершины Enter замыкает полигон выбранным цветом.</summary>
    [AvaloniaFact]
    public void Щелчки_ставят_вершины_Enter_замыкает_полигон_выбранным_цветом()
    {
        var (window, plot) = Show();

        DrawSquareA(window, plot);

        var polygon = Assert.Single(plot.Polygons);
        Assert.Equal("A", polygon.Name);
        Assert.Equal(Colors.Teal, polygon.Color);
        Assert.Equal(4, polygon.Vertices.Count);
        Assert.Equal(4, polygon.Vertices[1].X, 6);
        Assert.Empty(plot.DraftVertices);
        // Точка (2;2) внутри, (0;0) — в вершине, (10;10) снаружи. Точку ровно на границе мышью не поставить
        // (пиксель → данные даёт погрешность), её проверяют тесты геометрии T9.
        var inside = PolygonGeometry.PointsInside(Points, polygon.Vertices);
        Assert.Contains(0, inside);
        Assert.Contains(2, inside);
        Assert.DoesNotContain(1, inside);
    }

    /// <summary>Проверяемый сценарий: Вершина внутри другого полигона принимается.</summary>
    [AvaloniaFact]
    public void Вершина_внутри_другого_полигона_принимается()
    {
        var (window, plot) = Show();
        DrawSquareA(window, plot);

        Click(window, plot, 2, 3);

        Assert.Single(plot.DraftVertices);
        Assert.Null(plot.LastPolygonMessage);
    }

    /// <summary>Проверяемый сценарий: Замкнуть с двумя вершинами нельзя.</summary>
    [AvaloniaFact]
    public void Замкнуть_с_двумя_вершинами_нельзя()
    {
        var (window, plot) = Show();
        Click(window, plot, 6, 6);
        Click(window, plot, 8, 6);

        Key(window, PhysicalKey.Enter);

        Assert.Empty(plot.Polygons);
        Assert.Equal(2, plot.DraftVertices.Count);
        Assert.Equal("Нужно не меньше 3 вершин", plot.LastPolygonMessage);
    }

    /// <summary>Проверяемый сценарий: Backspace убирает последнюю вершину Esc отменяет полигон.</summary>
    [AvaloniaFact]
    public void Backspace_убирает_последнюю_вершину_Esc_отменяет_полигон()
    {
        var (window, plot) = Show();
        Click(window, plot, 6, 6);
        Click(window, plot, 8, 6);

        Key(window, PhysicalKey.Backspace);
        Assert.Single(plot.DraftVertices);

        Key(window, PhysicalKey.Escape);
        Assert.Empty(plot.DraftVertices);
        Assert.Empty(plot.Polygons);
    }

    /// <summary>Проверяемый сценарий: Правый щелчок по полигону и Удалить убирают его.</summary>
    [AvaloniaFact]
    public void Правый_щелчок_по_полигону_и_Удалить_убирают_его()
    {
        var (window, plot) = Show();
        DrawSquareA(window, plot);

        Click(window, plot, 2, 2, MouseButton.Right);
        var delete = plot.PolygonPopupContent!.GetSelfAndLogicalDescendants().OfType<Button>().Single();
        Assert.Equal("Удалить полигон A", delete.Content);
        delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(plot.Polygons);
    }

    /// <summary>Проверяемый сценарий: Второй полигон получает имя B а после удаления A новый снова A.</summary>
    [AvaloniaFact]
    public void Второй_полигон_получает_имя_B_а_после_удаления_A_новый_снова_A()
    {
        var (window, plot) = Show();
        DrawSquareA(window, plot);
        Click(window, plot, 6, 6);
        Click(window, plot, 9, 6);
        Click(window, plot, 9, 9);
        Key(window, PhysicalKey.Enter);
        Assert.Equal(["A", "B"], plot.Polygons.Select(p => p.Name));

        plot.DeletePolygon(plot.Polygons[0]);
        Click(window, plot, 0, 6);
        Click(window, plot, 3, 6);
        Click(window, plot, 3, 9);
        Key(window, PhysicalKey.Enter);

        Assert.Equal(["B", "A"], plot.Polygons.Select(p => p.Name));
    }

    /// <summary>Проверяемый сценарий: Выход из режима полигона отменяет недорисованный.</summary>
    [AvaloniaFact]
    public void Выход_из_режима_полигона_отменяет_недорисованный()
    {
        var (window, plot) = Show();
        Click(window, plot, 6, 6);

        plot.Mode = CrossPlotMode.Normal;

        Assert.Empty(plot.DraftVertices);
    }

    /// <summary>Проверяемый сценарий: В обычном режиме щелчок вершину не ставит.</summary>
    [AvaloniaFact]
    public void В_обычном_режиме_щелчок_вершину_не_ставит()
    {
        var (window, plot) = Show();
        plot.Mode = CrossPlotMode.Normal;

        Click(window, plot, 6, 6);

        Assert.Empty(plot.DraftVertices);
    }

    /// <summary>Проверяемый сценарий: Выбор цвета и режима полигона в модели.</summary>
    [Fact]
    public async Task Выбор_цвета_и_режима_полигона_в_модели()
    {
        var vm = new MainViewModel();

        await vm.SetPolygonColorCommand.Execute(Colors.Blue);
        vm.IsPolygonMode = true;

        Assert.Equal(Colors.Blue, vm.Chart.PolygonColor);
        Assert.Equal(CrossPlotMode.Polygon, vm.Chart.Mode);
        Assert.False(vm.IsZoomMode);
    }

    /// <summary>Диалог-заглушка: «пользователь открыл» файл с двумя точками.</summary>
    private sealed class OneFileDialogs : Services.IFileDialogService
    {
        /// <summary>Отдаёт файл с точками (1; 2; 3) и (4; 5; 6).</summary>
        public Task<Stream?> OpenCsvAsync() => Task.FromResult<Stream?>(new MemoryStream("1;2;3\n4;5;6\n"u8.ToArray()));

        /// <summary>Сохранение в этих тестах не нужно: как будто диалог закрыли.</summary>
        public Task<Stream?> SaveCsvAsync() => Task.FromResult<Stream?>(null);
    }

    /// <summary>Проверяемый сценарий: Новый файл убирает полигоны старых данных.</summary>
    [Fact]
    public async Task Новый_файл_убирает_полигоны_старых_данных()
    {
        var vm = new MainViewModel(new OneFileDialogs())
        {
            Chart = { Polygons = [new PlotPolygon("A", [new(0, 0), new(1, 0), new(0, 1)], Colors.Red)] },
        };

        await vm.OpenCsvCommand.Execute();

        Assert.Empty(vm.Chart.Polygons);
    }

    /// <summary>Проверяемый сценарий: Вложенный полигон создаётся а занятый цвет отклоняется.</summary>
    [AvaloniaFact]
    public void Вложенный_полигон_создаётся_а_занятый_цвет_отклоняется()
    {
        var (window, plot) = Show();
        try
        {
            DrawSquareA(window, plot);
            plot.PolygonColor = Colors.Teal;
            Click(window, plot, 1, 1);
            Click(window, plot, 3, 1);
            Click(window, plot, 3, 3);
            Click(window, plot, 1, 3);
            Assert.NotNull(plot.ClosePolygon());
            Assert.Single(plot.Polygons);
            plot.PolygonColor = Colors.Blue;
            Assert.Null(plot.ClosePolygon());
            Assert.Equal(2, plot.Polygons.Count);
            Assert.NotEqual(plot.Polygons[0].Color, plot.Polygons[1].Color);
        }
        finally { window.Close(); }
    }
}
