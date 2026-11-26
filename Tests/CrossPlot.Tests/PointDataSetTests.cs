using System.Reactive.Concurrency;
using CrossPlot.Chart;
using CrossPlot.Services;
using Microsoft.Reactive.Testing;

namespace CrossPlot.Tests;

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
