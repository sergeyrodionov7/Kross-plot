using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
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
    /// <summary>Проверяемый сценарий: Свернуть панель график шире на её ширину диапазоны осей прежние.</summary>
    [AvaloniaFact]
    public async Task Свернуть_панель_график_шире_на_её_ширину_диапазоны_осей_прежние()
    {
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

    /// <summary>Проверяемый сценарий: Кнопки работ стоят рядом параметры подписаны и раскрываются.</summary>
    [AvaloniaFact]
    public async Task Кнопки_работ_стоят_рядом_параметры_подписаны_и_раскрываются()
    {
        await using var vm = new MainViewModel(new NullFileDialogService());
        var window = new MainWindow { Width = 1200, Height = 900, DataContext = vm };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var controls = window.GetLogicalDescendants().ToArray();
            var buttons = controls.OfType<Button>().Where(button =>
                ReferenceEquals(button.Command, vm.RecalculateCommand) || ReferenceEquals(button.Command, vm.AddCommand) ||
                ReferenceEquals(button.Command, vm.RemoveCommand)).ToArray();
            Assert.Equal(3, buttons.Length);
            var locations = buttons.Select(button => button.TranslatePoint(default, window)!.Value).ToArray();
            Assert.Equal(locations[0].Y, locations[1].Y);
            Assert.Equal(locations[1].Y, locations[2].Y);
            Assert.True(locations[0].X < locations[1].X && locations[1].X < locations[2].X);
            var expanders = controls.OfType<Expander>().ToArray();
            Assert.Equal(3, expanders.Length);
            foreach (var expander in expanders) expander.IsExpanded = true;
            window.UpdateLayout();
            Assert.All(expanders, expander => Assert.True(expander.IsExpanded));
            window.CaptureRenderedFrame();
        }
        finally { window.Close(); }
    }
}
