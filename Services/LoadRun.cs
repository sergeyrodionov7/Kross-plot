using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Reactive.Linq;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CrossPlot.Chart;
using CrossPlot.ViewModels;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;

namespace CrossPlot.Services;

/// <summary>Замер готовых кадров при двух одновременных пакетных работах.</summary>
public static class LoadRun
{
    public const string Switch = "--нагрузка";
    public const int PointCount = 30_000;

    /// <summary>Создаёт заданное число случайных точек в пределах X/Y 0–1000 и C 0–100; переданный генератор позволяет повторить набор.</summary>
    public static PlotPoint[] RandomPoints(int count, Random random) =>
        Enumerable.Range(0, count).Select(_ => new PlotPoint(random.NextDouble() * 1000,
            random.NextDouble() * 1000, random.NextDouble() * 100)).ToArray();

    /// <summary>Прогревает окно 2 секунды, измеряет кадры и изменения 10 секунд при двух работах, затем останавливает их и закрывает приложение.</summary>
    public static async Task RunAsync(Window window, MainViewModel viewModel, IAppLog log,
        Action<string> status, Action exit)
    {
        // Место для добавления оставлено в пределах общего лимита 30 000.
        await viewModel.LoadPointsAsync(RandomPoints(PointCount - 100, new Random(1)));
        var points = viewModel.Chart.Points;
        viewModel.AddSlot.BatchCount = viewModel.RemoveSlot.BatchCount = "30000";
        viewModel.AddSlot.BatchSize = viewModel.RemoveSlot.BatchSize = "1";
        viewModel.AddSlot.DelayMs = viewModel.RemoveSlot.DelayMs = "20";
        viewModel.AddXTo = viewModel.AddYTo = "1000";

        long applied = 0;
        void OnPointsChanged(object? sender, NotifyCollectionChangedEventArgs e) => applied++;
        points.CollectionChanged += OnPointsChanged;
        try
        {
            await viewModel.AddCommand.Execute();
            await viewModel.RemoveCommand.Execute();
            var plot = window.GetVisualDescendants().OfType<CrossPlotControl>().First();
            status("Замер: две пакетные работы, до 30 000 точек — прогрев");
            await Task.Delay(TimeSpan.FromSeconds(2));
            var firstFrame = plot.RenderedFrames;
            var firstApplied = applied;
            var watch = Stopwatch.StartNew();
            await Task.Delay(TimeSpan.FromSeconds(10));
            var seconds = watch.Elapsed.TotalSeconds;
            var line = $"Замер: точек {points.Count}, две работы, " +
                $"изменений {(applied - firstApplied) / seconds:0}/с, " +
                $"кадров {(plot.RenderedFrames - firstFrame) / seconds:0.0}/с";
            log.Info(line);
            status(line);
        }
        finally
        {
            points.CollectionChanged -= OnPointsChanged;
            await viewModel.StopJobsAsync();
        }
        exit();
    }
}
