using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using Avalonia.Media;
using CrossPlot.Chart;
using CrossPlot.Services;
using Microsoft.Reactive.Testing;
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

public class PointDataSetTests
{
    [Fact]
    public async Task Два_писателя_входят_одновременно_а_кадр_ждёт_конца_пакетов()
    {
        // Arrange
        var ui = new TestScheduler();
        using var chart = new CrossPlotModel(uiScheduler: ui);
        using var data = new PointDataSet(chart);
        ui.AdvanceBy(1);
        using var bothWriting = new CountdownEvent(2);
        using var finishBatches = new ManualResetEventSlim();
        var cancellation = TestContext.Current.CancellationToken;

        // Записывает две точки под разделяемой блокировкой с управляемым барьером посередине, чтобы проверить ожидание публикации.
        Task Writer(long firstKey) => Task.Run(() =>
        {
            data.PublicationGate.EnterReadLock();
            try
            {
                data.Points[firstKey] = new(1, 1, 10);
                bothWriting.Signal();
                if (!finishBatches.Wait(TimeSpan.FromSeconds(5), cancellation))
                    throw new TimeoutException("Тест не разрешил завершить запись пакета.");
                data.Points[firstKey + 1] = new(2, 2, 20);
            }
            finally
            {
                data.PublicationGate.ExitReadLock();
            }
        }, cancellation);

        // Act
        var first = Writer(10);
        var second = Writer(20);
        Task? publication = null;
        bool publishedBeforeBatchesCompleted;
        int pointCountBeforeBatchesCompleted;
        try
        {
            if (!bothWriting.Wait(TimeSpan.FromSeconds(5), cancellation))
                throw new TimeoutException("Оба писателя не вошли в пакет одновременно.");
            publication = Task.Run(() =>
            {
                data.Publish();
            }, cancellation);
            if (!SpinWait.SpinUntil(() => data.PublicationGate.WaitingWriteCount == 1, TimeSpan.FromSeconds(5)))
                throw new TimeoutException("Публикация не встала в очередь за писателями.");
            publishedBeforeBatchesCompleted = publication.IsCompleted;
            ui.AdvanceBy(1);
            pointCountBeforeBatchesCompleted = chart.Frame.Snapshot.Points.Count;
        }
        finally
        {
            finishBatches.Set();
            await Task.WhenAll(first, second);
            if (publication is not null)
                await publication;
        }

        ui.AdvanceBy(1);

        // Assert
        Assert.False(publishedBeforeBatchesCompleted);
        Assert.Equal(0, pointCountBeforeBatchesCompleted);
        Assert.Equal([10L, 11L, 20L, 21L], chart.Frame.Snapshot.Keys);
    }

    [Fact]
    public void Публикация_старого_набора_не_затрагивает_новый()
    {
        // Arrange
        using var chart = new CrossPlotModel(uiScheduler: ImmediateScheduler.Instance);
        using var oldData = new PointDataSet(chart);
        using var currentData = new PointDataSet(chart);
        currentData.Points[0] = new(10, 20, 30);
        currentData.Publish();

        // Act
        oldData.Points[0] = new(99, 99, 99);
        oldData.Publish();

        // Assert
        Assert.Equal(new PlotPoint(10, 20, 30), Assert.Single(chart.Frame.Snapshot.Points));
    }
}

public class SourceTests
{
    [Fact]
    public async Task Фоновая_публикация_копирует_координаты_и_скрытие_до_возврата_в_UI()
    {
        // Arrange
        var ui = new TestScheduler();
        using var model = new CrossPlotModel(uiScheduler: ui);
        var source = new ConcurrentDictionary<long, PlotPoint>();
        source[20] = new(2, 3, 40);
        source[10] = new(1, 2, 30);
        model.Source = source;
        ui.AdvanceBy(1);
        var generation = model.SourceGeneration;

        // Act
        await Task.Run(() => model.NotifyChanged(generation, [20]), TestContext.Current.CancellationToken);
        source[20] = new(99, 99, 99);
        source.TryRemove(10, out _);
        ui.AdvanceBy(1);

        // Assert
        Assert.Equal([10L, 20L], model.Frame.Snapshot.Keys);
        Assert.Equal(new PlotPoint(2, 3, 40), model.Frame.Snapshot.Points[1]);
        Assert.Equal([1], model.Frame.HiddenIndices);
    }

    [Fact]
    public void Замена_источника_отсекает_готовый_кадр_и_уведомление_старой_работы()
    {
        // Arrange
        var ui = new TestScheduler();
        using var model = new CrossPlotModel(uiScheduler: ui);
        model.Source = new ConcurrentDictionary<long, PlotPoint>([new(0, new(1, 1, 1))]);
        var oldGeneration = model.SourceGeneration;
        model.NotifyChanged(oldGeneration, [0]);

        // Act
        model.Source = new ConcurrentDictionary<long, PlotPoint>([new(0, new(9, 9, 9))]);
        model.NotifyChanged(oldGeneration, [0]);
        ui.AdvanceBy(1);

        // Assert
        Assert.Equal(new PlotPoint(9, 9, 9), Assert.Single(model.Frame.Snapshot.Points));
        Assert.Empty(model.Frame.HiddenIndices);
        Assert.Equal(model.SourceGeneration, model.Frame.Generation);
    }

    [Fact]
    public void Dispose_отменяет_ожидающие_публикации()
    {
        // Arrange
        var ui = new TestScheduler();
        var model = new CrossPlotModel(uiScheduler: ui);
        model.Source[0] = new(1, 2, 3);
        model.NotifyChanged(model.SourceGeneration);

        // Act
        model.Dispose();
        ui.AdvanceBy(1);

        // Assert
        Assert.Same(PlotFrame.Empty, model.Frame);
    }
}

internal static class PointTestData
{
    /// <summary>Подключает тестовый список как новый конкурентный источник с ключами по индексам; модель сама публикует его снимок.</summary>
    public static void SetPoints(this CrossPlotModel model, IReadOnlyList<PlotPoint> points) =>
        model.Source = new ConcurrentDictionary<long, PlotPoint>(
            points.Select((point, index) => new KeyValuePair<long, PlotPoint>(index, point)));
}
