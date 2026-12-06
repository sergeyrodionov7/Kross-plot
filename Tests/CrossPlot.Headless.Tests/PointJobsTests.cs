using Avalonia.Headless.XUnit;
using CrossPlot.Chart;
using CrossPlot.Services;
using CrossPlot.ViewModels;

namespace CrossPlot.Headless.Tests;

public class PointJobsTests
{
    [AvaloniaFact]
    public async Task Две_работы_меняют_общий_набор_и_останавливаются_независимо()
    {
        // Arrange
        await using var model = new MainViewModel();
        await model.LoadPointsAsync([new(1, 1, 10), new(2, 2, 20)]);
        var collection = model.Chart.Points;
        model.AddSlot.BatchSize = model.RemoveSlot.BatchSize = "1";
        model.AddSlot.DelayMs = model.RemoveSlot.DelayMs = "60000";

        // Act
        await model.AddCommand.Execute();
        var countAfterAdd = collection.Count;
        await model.RemoveCommand.Execute();
        var bothRunning = model.AddSlot.IsRunning && model.RemoveSlot.IsRunning;
        await model.RemoveCommand.Execute();

        // Assert
        Assert.Equal(3, countAfterAdd);
        Assert.Equal(2, collection.Count);
        Assert.True(bothRunning);
        Assert.True(model.AddSlot.IsRunning);
        Assert.False(model.RemoveSlot.IsRunning);
        Assert.Same(collection, model.Chart.Points);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Выбор_CSV_при_активных_работах_зависит_от_подтверждения(bool confirmed)
    {
        // Arrange
        var dialogs = new ImportDialogs(confirmed);
        await using var model = new MainViewModel(dialogs);
        dialogs.JobsRunning = () => model.AddSlot.IsRunning || model.RemoveSlot.IsRunning;
        model.AddSlot.BatchSize = model.RemoveSlot.BatchSize = "1";
        model.AddSlot.DelayMs = model.RemoveSlot.DelayMs = "60000";
        await model.LoadPointsAsync([new(1, 1, 10), new(2, 2, 20)]);
        await model.AddCommand.Execute();
        await model.RemoveCommand.Execute();
        var before = model.Chart.Points;

        // Act
        await model.OpenCsvCommand.Execute();

        // Assert
        Assert.Equal(1, dialogs.Confirmations);
        Assert.Equal(confirmed ? 1 : 0, dialogs.FileSelections);
        Assert.Equal(!confirmed, model.AddSlot.IsRunning);
        Assert.Equal(!confirmed, model.RemoveSlot.IsRunning);
        if (confirmed)
        {
            Assert.False(dialogs.JobsRunningAtFileSelection);
            Assert.Equal(new PlotPoint(8, 9, 10), Assert.Single(model.Chart.Points));
        }
        else
        {
            Assert.Same(before, model.Chart.Points);
        }
    }

    private sealed class ImportDialogs(bool confirmed) : IFileDialogService
    {
        public int Confirmations { get; private set; }
        public int FileSelections { get; private set; }
        public bool JobsRunningAtFileSelection { get; private set; }
        public Func<bool> JobsRunning { get; set; } = () => false;

        public Task<bool> ConfirmStopJobsAsync()
        {
            Confirmations++;
            return Task.FromResult(confirmed);
        }

        public Task<Stream?> OpenCsvAsync()
        {
            FileSelections++;
            JobsRunningAtFileSelection = JobsRunning();
            return Task.FromResult<Stream?>(new MemoryStream("8;9;10\n"u8.ToArray()));
        }

        public Task<Stream?> SaveCsvAsync() => Task.FromResult<Stream?>(null);
    }
}
