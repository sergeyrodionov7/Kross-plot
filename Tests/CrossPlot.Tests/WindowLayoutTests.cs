using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using CrossPlot.Chart;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;
using CrossPlot.Services;
using CrossPlot.ViewModels;
using CrossPlot.Views;

namespace CrossPlot.Tests;

/// <summary>Раскладка главного окна (US-4, сценарий 5): свёрнутая панель отдаёт место графику.</summary>
public class WindowLayoutTests
{
    [AvaloniaFact]
    public async Task Свернуть_панель_график_шире_на_её_ширину_диапазоны_осей_прежние()
    {
        var vm = new MainViewModel(new NullFileDialogService())
        {
            Chart = { Points = [new PlotPoint(0, 0, 0), new PlotPoint(10, 10, 100)], XRange = new AxisRange(2, 8) },
        };
        var window = new MainWindow { Width = 1200, Height = 800, DataContext = vm };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var plot = window.GetLogicalDescendants().OfType<CrossPlotControl>().Single();
        var openWidth = plot.Bounds.Width;

        await vm.TogglePanelCommand.Execute();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var closedWidth = plot.Bounds.Width;

        // Панель — 340 px, вместо неё остаётся узкая кнопка «◀ Точки».
        Assert.InRange(closedWidth - openWidth, 250, 340);
        Assert.Equal(new AxisRange(2, 8), vm.Chart.XRange);

        await vm.TogglePanelCommand.Execute();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.Equal(openWidth, plot.Bounds.Width);
    }
}
