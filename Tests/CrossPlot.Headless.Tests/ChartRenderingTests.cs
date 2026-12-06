using System.Diagnostics;
using System.Reactive.Concurrency;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CrossPlot.Chart;
using CrossPlot.Services;
using Microsoft.Reactive.Testing;
using ReactiveUI;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;

namespace CrossPlot.Headless.Tests;

public class SourceTests
{
    [AvaloniaFact]
    public async Task Привязанный_контрол_рисует_новый_кадр_из_фонового_источника()
    {
        // Arrange
        using var model = new CrossPlotModel(uiScheduler: new SynchronizationContextScheduler(
            SynchronizationContext.Current!));
        var plot = new CrossPlotControl { DataContext = model };
        plot.Bind(CrossPlotControl.FrameProperty, new Binding(nameof(CrossPlotModel.Frame)));
        var window = new Window { Width = 800, Height = 600, Content = plot };
        try
        {
            window.Show();

            // Act
            await Task.Run(() =>
            {
                model.Source[10] = new(0, 0, 0);
                model.Source[20] = new(10, 10, 100);
                model.NotifyChanged(model.SourceGeneration, [10]);
            }, TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame();

            // Assert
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

[Collection(ChartRenderingLoadCollection.Name)]
public class LoadTests
{
    [AvaloniaFact]
    public void Тридцать_тысяч_точек_пакетная_публикация_не_теряет_изменения()
    {
        // Arrange
        var ui = new TestScheduler();
        using var chart = new CrossPlotModel(uiScheduler: ui);
        using var data = new PointDataSet(chart, LoadRun.RandomPoints(30_000, new Random(1)));
        var plot = new CrossPlotControl();
        using var binding = chart.WhenAnyValue(x => x.Frame).Subscribe(frame => plot.Frame = frame);
        var window = new Window { Width = 1200, Height = 800, Content = plot };
        window.Show();
        try
        {
            // Act
            var watch = Stopwatch.StartNew();
            for (var batch = 0; batch < 120; batch++)
            {
                data.PublicationGate.EnterReadLock();
                try
                {
                    for (var index = batch * 16; index < (batch + 1) * 16; index++)
                        data.Points[index] = data.Points[index] with { C = 100 };
                }
                finally { data.PublicationGate.ExitReadLock(); }
                data.Publish();
                ui.AdvanceBy(1);
                window.CaptureRenderedFrame();
            }

            // Assert
            Assert.Equal(30_000, chart.Frame.Snapshot.Count);
            Assert.All(chart.Frame.Snapshot.Points.Take(1920), point => Assert.Equal(100, point.C));
            Assert.Empty(chart.Frame.HiddenIndices);
            TestContext.Current.TestOutputHelper?.WriteLine($"120 кадров по 30 000 точек: {watch.Elapsed.TotalMilliseconds / 120:0.0} мс/кадр (headless).");
        }
        finally { window.Close(); }
    }
}

/// <summary>Нагрузочный сценарий отрисовки выполняется отдельно от остальных headless-тестов.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ChartRenderingLoadCollection
{
    public const string Name = "Нагрузка отрисовки";
}
