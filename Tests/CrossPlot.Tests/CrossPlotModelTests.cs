using System.Reactive.Concurrency;
using Avalonia.Media;
using CrossPlot.Chart;
using ReactiveUI;

namespace CrossPlot.Tests;

/// <summary>Модель графика библиотеки (T18, US-6, сценарий 2): подписка через WhenAnyValue без своих мостов.</summary>
public class CrossPlotModelTests
{
    private static readonly PlotPolygon Square =
        new("A", [new(0, 0), new(3, 0), new(3, 3), new(0, 3)], Colors.Red);

    // Всё мгновенно: и затишье, и фон, и возврат в UI-поток.
    private static CrossPlotModel Model() =>
        new(new PolygonPointsService(ImmediateScheduler.Instance, ImmediateScheduler.Instance), ImmediateScheduler.Instance);

    [Fact]
    public void Изменения_точек_приходят_через_WhenAnyValue()
    {
        // Arrange
        using var model = Model();
        var seen = new List<int>();
        using var _ = model.WhenAnyValue(x => x.Points).Subscribe(p => seen.Add(p.Count));

        // Act
        model.SetPoints([new(1, 1, 1)]);
        model.SetPoints([new(1, 1, 1), new(2, 2, 2)]);

        // Assert
        Assert.Equal([0, 1, 2], seen); // первое значение — сразу при подписке
    }

    [Fact]
    public void Точки_в_полигонах_пересчитываются_по_точкам_и_полигонам()
    {
        // Arrange
        using var model = Model();
        model.SetPoints([new(1, 1, 10), new(5, 5, 20), new(2, 2, 30)]);

        var rowsWithoutPolygons = model.PointsInPolygons.ToArray();

        // Act
        model.Polygons = [Square];
        var rowsInsideSquare = model.PointsInPolygons.ToArray();
        model.SetPoints([new(9, 9, 10)]);

        // Assert
        Assert.Equal([1, 2, 3], rowsWithoutPolygons.Select(r => r.Number));
        Assert.Equal([1, 3], rowsInsideSquare.Select(r => r.Number));
        Assert.All(rowsInsideSquare, r => Assert.Equal("A", r.Polygon));
        Assert.Empty(model.PointsInPolygons);
    }

    [Fact]
    public void Сброс_осей_возвращает_подбор_по_данным()
    {
        // Arrange
        using var model = Model();
        model.XRange = new AxisRange(1, 2);
        model.YRange = new AxisRange(3, 4);

        // Act
        model.ResetAxes();

        // Assert
        Assert.Null(model.XRange);
        Assert.Null(model.YRange);
    }

    [Fact]
    public void После_Dispose_список_больше_не_пересчитывается()
    {
        // Arrange
        var model = Model();
        model.SetPoints([new(1, 1, 1)]);

        // Act
        model.Dispose();
        model.Source[1] = new(2, 2, 2);
        model.NotifyChanged(model.SourceGeneration);

        // Assert
        Assert.Single(model.PointsInPolygons);
    }
}
