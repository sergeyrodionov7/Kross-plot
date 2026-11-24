using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CrossPlot.Chart;
using CrossPlot.ViewModels;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;

namespace CrossPlot.Services;

/// <summary>Замер готовых кадров при трёх одновременных пакетных работах.</summary>
public static class LoadRun
{
    public const string Switch = "--нагрузка";
    public const int PointCount = 30_000;

    /// <summary>Создаёт заданное число случайных точек в пределах X/Y 0–1000 и C 0–100; переданный генератор позволяет повторить набор.</summary>
    public static PlotPoint[] RandomPoints(int count, Random random) =>
        Enumerable.Range(0, count).Select(_ => new PlotPoint(random.NextDouble() * 1000,
            random.NextDouble() * 1000, random.NextDouble() * 100)).ToArray();

    /// <summary>Прогревает окно 2 секунды, измеряет кадры и изменения 10 секунд при трёх работах, затем останавливает их и закрывает приложение.</summary>
    public static async Task RunAsync(Window window, MainViewModel viewModel, IAppLog log,
        Action<string> status, Action exit)
    {
        // Место для добавления оставлено в пределах общего лимита 30 000.
        await viewModel.LoadPointsAsync(RandomPoints(PointCount - 100, new Random(1)));
        var data = viewModel.Data;
        var service = new RecalcService();
        using var stop = new CancellationTokenSource();
        var settings = new BatchSettings(30_000, 1, TimeSpan.FromMilliseconds(20));
        var recalcSettings = new BatchSettings(30_000, 16, TimeSpan.FromMilliseconds(16));
        long applied = 0;
        // Атомарно суммирует применённые точки трёх работ для замера изменений в секунду.
        void Progress(BatchProgress batch) => Interlocked.Add(ref applied, batch.Applied);
        var remove = Task.Run(() => service.RemoveAsync(data, settings, Progress, stop.Token));
        var add = Task.Run(() => service.AddAsync(data, settings, new AxisRange(0, 1000),
            new AxisRange(0, 1000), Progress, stop.Token));
        var recalc = Task.Run(() => service.RecalculateAsync(data, long.MaxValue, recalcSettings,
            (point, _) => Task.FromResult(point with { C = point.C + 1 }), Progress, stop.Token));
        try
        {
            var plot = window.GetVisualDescendants().OfType<CrossPlotControl>().First();
            status("Замер: три пакетные работы, до 30 000 точек — прогрев");
            await Task.Delay(TimeSpan.FromSeconds(2));
            var firstFrame = plot.RenderedFrames;
            var firstApplied = Interlocked.Read(ref applied);
            var watch = Stopwatch.StartNew();
            await Task.Delay(TimeSpan.FromSeconds(10));
            var seconds = watch.Elapsed.TotalSeconds;
            var line = $"Замер: точек {data.Points.Count}, три работы, " +
                $"изменений {(Interlocked.Read(ref applied) - firstApplied) / seconds:0}/с, " +
                $"кадров {(plot.RenderedFrames - firstFrame) / seconds:0.0}/с";
            log.Info(line);
            status(line);
        }
        finally
        {
            stop.Cancel();
            try { await Task.WhenAll(remove, add, recalc); }
            catch (OperationCanceledException) { }
        }
        exit();
    }
}
