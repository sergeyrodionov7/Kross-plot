using System.Diagnostics;
using System.Reactive.Concurrency;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using CrossPlot.Chart;
using CrossPlot.Services;
using Microsoft.Reactive.Testing;
using ReactiveUI;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;

namespace CrossPlot.Tests;

[Collection(RealTimeCollection.Name)]
public class LoadTests
{
    /// <summary>Проверяемый сценарий: Тридцать тысяч точек пакетная публикация не теряет изменения.</summary>
    [AvaloniaFact]
    public void Тридцать_тысяч_точек_пакетная_публикация_не_теряет_изменения()
    {
        var ui = new TestScheduler();
        using var chart = new CrossPlotModel(uiScheduler: ui);
        using var data = new PointDataSet(chart, LoadRun.RandomPoints(30_000, new Random(1)));
        var plot = new CrossPlotControl();
        using var binding = chart.WhenAnyValue(x => x.Frame).Subscribe(frame => plot.Frame = frame);
        var window = new Window { Width = 1200, Height = 800, Content = plot };
        window.Show();
        var watch = Stopwatch.StartNew();
        try
        {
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
            Assert.Equal(30_000, chart.Frame.Snapshot.Count);
            Assert.All(chart.Frame.Snapshot.Points.Take(1920), point => Assert.Equal(100, point.C));
            Assert.Empty(chart.Frame.HiddenIndices);
            TestContext.Current.TestOutputHelper?.WriteLine($"120 кадров по 30 000 точек: {watch.Elapsed.TotalMilliseconds / 120:0.0} мс/кадр (headless).");
        }
        finally { window.Close(); }
    }
}
