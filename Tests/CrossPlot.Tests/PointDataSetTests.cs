using System.Reactive.Concurrency;
using CrossPlot.Chart;
using CrossPlot.Services;
using Microsoft.Reactive.Testing;

namespace CrossPlot.Tests;

public class PointDataSetTests
{
    /// <summary>Проверяемый сценарий: Два писателя входят одновременно а кадр ждёт конца пакетов.</summary>
    [Fact]
    public async Task Два_писателя_входят_одновременно_а_кадр_ждёт_конца_пакетов()
    {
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
                Assert.True(finishBatches.Wait(TimeSpan.FromSeconds(5), cancellation));
                data.Points[firstKey + 1] = new(2, 2, 20);
            }
            finally
            {
                data.PublicationGate.ExitReadLock();
            }
        }, cancellation);

        var first = Writer(10);
        var second = Writer(20);
        Task? publication = null;
        try
        {
            Assert.True(bothWriting.Wait(TimeSpan.FromSeconds(5), cancellation));
            publication = Task.Run(() =>
            {
                data.Publish();
            }, cancellation);
            Assert.True(SpinWait.SpinUntil(() => data.PublicationGate.WaitingWriteCount == 1,
                TimeSpan.FromSeconds(5)));
            Assert.False(publication.IsCompleted);
            ui.AdvanceBy(1);
            Assert.Empty(chart.Frame.Snapshot.Points);
        }
        finally
        {
            finishBatches.Set();
            await Task.WhenAll(first, second);
            if (publication is not null)
                await publication;
        }

        ui.AdvanceBy(1);
        Assert.Equal([10L, 11L, 20L, 21L], chart.Frame.Snapshot.Keys);
    }

    /// <summary>Проверяемый сценарий: Публикация старого набора не затрагивает новый.</summary>
    [Fact]
    public void Публикация_старого_набора_не_затрагивает_новый()
    {
        using var chart = new CrossPlotModel(uiScheduler: ImmediateScheduler.Instance);
        using var oldData = new PointDataSet(chart);
        using var currentData = new PointDataSet(chart);
        currentData.Points[0] = new(10, 20, 30);
        currentData.Publish();
        oldData.Points[0] = new(99, 99, 99);
        oldData.Publish();

        Assert.Equal(new PlotPoint(10, 20, 30), Assert.Single(chart.Frame.Snapshot.Points));
    }
}
