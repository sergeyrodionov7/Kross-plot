using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using CrossPlot.Chart;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;

namespace CrossPlot.Headless.Tests;

public class ChartRenderingTests
{
    [AvaloniaFact]
    public void График_перерисовывается_при_добавлении_и_удалении_в_той_же_коллекции()
    {
        // Arrange
        using var model = new CrossPlotModel();
        model.Points.Add(new(0, 0, 30));
        var plot = new CrossPlotControl { DataContext = model };
        plot.Bind(CrossPlotControl.PointsProperty, new Binding(nameof(CrossPlotModel.Points)));
        var window = new Window { Width = 800, Height = 600, Content = plot };
        try
        {
            window.Show();
            window.CaptureRenderedFrame();
            var initial = plot.RenderedFrames;

            // Act
            model.Points.Add(new(10, 10, 100));
            window.CaptureRenderedFrame();
            var afterAdd = plot.RenderedFrames;
            model.Points.RemoveAt(1);
            window.CaptureRenderedFrame();

            // Assert
            Assert.Same(model.Points, plot.Points);
            Assert.Single(plot.Points!);
            Assert.True(afterAdd > initial);
            Assert.True(plot.RenderedFrames > afterAdd);
        }
        finally
        {
            window.Close();
        }
    }
}
