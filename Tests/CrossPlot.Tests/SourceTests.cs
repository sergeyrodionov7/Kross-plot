using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CrossPlot.Chart;
using Microsoft.Reactive.Testing;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;

namespace CrossPlot.Tests;

public class SourceTests
{
    /// <summary>Проверяемый сценарий: Фоновая публикация копирует координаты и скрытие до возврата в UI.</summary>
    [Fact]
    public async Task Фоновая_публикация_копирует_координаты_и_скрытие_до_возврата_в_UI()
    {
        var ui = new TestScheduler();
        using var model = new CrossPlotModel(uiScheduler: ui);
        var source = new ConcurrentDictionary<long, PlotPoint>();
        source[20] = new(2, 3, 40);
        source[10] = new(1, 2, 30);
        model.Source = source;
        ui.AdvanceBy(1);
        var generation = model.SourceGeneration;

        await Task.Run(() => model.NotifyChanged(generation, [20]), TestContext.Current.CancellationToken);
        source[20] = new(99, 99, 99);
        source.TryRemove(10, out _);
        ui.AdvanceBy(1);

        Assert.Equal([10L, 20L], model.Frame.Snapshot.Keys);
        Assert.Equal(new PlotPoint(2, 3, 40), model.Frame.Snapshot.Points[1]);
        Assert.Equal([1], model.Frame.HiddenIndices);
    }

    /// <summary>Проверяемый сценарий: Замена источника отсекает готовый кадр и уведомление старой работы.</summary>
    [Fact]
    public void Замена_источника_отсекает_готовый_кадр_и_уведомление_старой_работы()
    {
        var ui = new TestScheduler();
        using var model = new CrossPlotModel(uiScheduler: ui);
        model.Source = new ConcurrentDictionary<long, PlotPoint>([new(0, new(1, 1, 1))]);
        var oldGeneration = model.SourceGeneration;
        model.NotifyChanged(oldGeneration, [0]);

        model.Source = new ConcurrentDictionary<long, PlotPoint>([new(0, new(9, 9, 9))]);
        model.NotifyChanged(oldGeneration, [0]);
        ui.AdvanceBy(1);

        Assert.Equal(new PlotPoint(9, 9, 9), Assert.Single(model.Frame.Snapshot.Points));
        Assert.Empty(model.Frame.HiddenIndices);
        Assert.Equal(model.SourceGeneration, model.Frame.Generation);
    }

    /// <summary>Проверяемый сценарий: Dispose отменяет ожидающие публикации.</summary>
    [Fact]
    public void Dispose_отменяет_ожидающие_публикации()
    {
        var ui = new TestScheduler();
        var model = new CrossPlotModel(uiScheduler: ui);
        model.Source[0] = new(1, 2, 3);
        model.NotifyChanged(model.SourceGeneration);
        model.Dispose();
        ui.AdvanceBy(1);
        Assert.Same(PlotFrame.Empty, model.Frame);
    }

    /// <summary>Проверяемый сценарий: Привязанный контрол рисует новый кадр из фонового источника.</summary>
    [AvaloniaFact]
    public async Task Привязанный_контрол_рисует_новый_кадр_из_фонового_источника()
    {
        using var model = new CrossPlotModel(uiScheduler: new SynchronizationContextScheduler(
            SynchronizationContext.Current!));
        var plot = new CrossPlotControl { DataContext = model };
        plot.Bind(CrossPlotControl.FrameProperty, new Binding(nameof(CrossPlotModel.Frame)));
        var window = new Window { Width = 800, Height = 600, Content = plot };
        try
        {
            window.Show();
            await Task.Run(() =>
            {
                model.Source[10] = new(0, 0, 0);
                model.Source[20] = new(10, 10, 100);
                model.NotifyChanged(model.SourceGeneration, [10]);
            }, TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame();

            Assert.Same(model.Frame, plot.Frame);
            Assert.Equal(2, plot.Frame!.Snapshot.Count);
            Assert.Contains(0, plot.Frame.HiddenIndices);
            Assert.True(plot.DataToScreen(10, 10).X > plot.DataToScreen(0, 0).X);
        }
        finally
        {
            window.Close();
        }
    }
}
