using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using CrossPlot.Chart;
using CrossPlot.Services;
using CrossPlot.ViewModels;
using CrossPlot.Views;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;

namespace CrossPlot.Headless.Tests;

/// <summary>Раскладка главного окна (US-4, сценарий 5): свёрнутая панель отдаёт место графику.</summary>
public class WindowLayoutTests
{
    [AvaloniaFact]
    public async Task Свернуть_панель_график_шире_на_её_ширину_диапазоны_осей_прежние()
    {
        // Arrange
        var vm = new MainViewModel(new NullFileDialogService())
        {
            Chart = { XRange = new AxisRange(2, 8) },
        };
        await vm.LoadPointsAsync([new PlotPoint(0, 0, 0), new PlotPoint(10, 10, 100)]);
        vm.Chart.XRange = new AxisRange(2, 8);
        var window = new MainWindow { Width = 1200, Height = 800, DataContext = vm };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var plot = window.GetLogicalDescendants().OfType<CrossPlotControl>().Single();
        var openWidth = plot.Bounds.Width;

        // Act
        await vm.TogglePanelCommand.Execute();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var closedWidth = plot.Bounds.Width;
        var rangeWithClosedPanel = vm.Chart.XRange;
        await vm.TogglePanelCommand.Execute();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        // Assert
        // Панель занимает 340 px. После сворачивания часть места остаётся у кнопки «◀ Точки».
        Assert.InRange(closedWidth - openWidth, 250, 340);
        Assert.Equal(new AxisRange(2, 8), rangeWithClosedPanel);
        Assert.Equal(openWidth, plot.Bounds.Width);
    }

    [AvaloniaFact]
    public async Task Кнопки_работ_стоят_рядом_параметры_подписаны_и_раскрываются()
    {
        // Arrange
        await using var vm = new MainViewModel(new NullFileDialogService());
        var window = new MainWindow { Width = 1200, Height = 900, DataContext = vm };
        try
        {
            // Act
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var controls = window.GetLogicalDescendants().ToArray();
            var buttons = controls.OfType<Button>().Where(button =>
                ReferenceEquals(button.Command, vm.RecalculateCommand) || ReferenceEquals(button.Command, vm.AddCommand) ||
                ReferenceEquals(button.Command, vm.RemoveCommand)).ToArray();

            var locations = buttons.Select(button => button.TranslatePoint(default, window)!.Value).ToArray();
            var expanders = controls.OfType<Expander>().ToArray();
            foreach (var expander in expanders) expander.IsExpanded = true;
            window.UpdateLayout();
            var expandedStates = expanders.Select(expander => expander.IsExpanded).ToArray();
            window.CaptureRenderedFrame();

            // Assert
            Assert.Equal(3, buttons.Length);
            Assert.Equal(locations[0].Y, locations[1].Y);
            Assert.Equal(locations[1].Y, locations[2].Y);
            Assert.True(locations[0].X < locations[1].X && locations[1].X < locations[2].X);
            Assert.Equal(3, expandedStates.Length);
            Assert.All(expandedStates, expanded => Assert.True(expanded));
        }
        finally { window.Close(); }
    }
}
