using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using CrossPlot.Chart;
using CrossPlot.Services;
using CrossPlot.ViewModels;
using Microsoft.Reactive.Testing;

namespace CrossPlot.Tests;

[Collection(RealTimeCollection.Name)]
public class RecalcTests
{
    private static readonly PlotPoint[] Golden = [new(1, 2, 40), new(3, 4, 100), new(5, 6, 0)];
    private static readonly BatchSettings Once = new(1, 3, TimeSpan.Zero);
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    /// <summary>Создаёт модель графика с мгновенной публикацией и расчётом панели для управляемых тестов работ.</summary>
    private static CrossPlotModel Chart() => new(uiScheduler: ImmediateScheduler.Instance);
    /// <summary>Возвращает завершённый тестовый шаг пересчёта со сдвигом X на единицу.</summary>
    private static Task<PlotPoint> PlusOne(PlotPoint point, CancellationToken _) => Task.FromResult(point with { X = point.X + 1 });

    [Fact]
    public async Task Пакеты_без_повторов_остаток_завершает_пересчёт()
    {
        // Arrange
        using var chart = Chart();
        using var data = new PointDataSet(chart, Golden);
        var events = new List<BatchProgress>();

        // Act
        var result = await new RecalcService().RecalculateAsync(data, 1,
            new BatchSettings(10, 2, TimeSpan.Zero), PlusOne, events.Add, Token, seed: 1);

        // Assert
        Assert.Equal(2, result.Batches);
        Assert.Equal([2, 1], events.Select(progress => progress.Applied));
        Assert.Equal(Golden.Select(point => point.X + 1), chart.Points.Select(point => point.X));
        Assert.Empty(chart.Frame.HiddenIndices);
    }

    [Fact]
    public async Task Первый_пакет_сразу_пауза_только_между_пакетами()
    {
        // Arrange
        using var chart = Chart();
        using var data = new PointDataSet(chart);
        var time = new TestScheduler();
        var events = new ConcurrentQueue<(long Time, BatchProgress Progress)>();

        // Act
        var run = new RecalcService(time).AddAsync(data, new BatchSettings(2, 2, TimeSpan.FromMilliseconds(100)),
            new AxisRange(10, 20), new AxisRange(-10, -5), p => events.Enqueue((time.Clock, p)), Token, seed: 1);

        var countBeforeDelay = data.Points.Count;
        var completedBeforeDelay = run.IsCompleted;
        time.AdvanceBy(TimeSpan.FromMilliseconds(100).Ticks);
        await run.WaitAsync(TimeSpan.FromSeconds(5), Token);

        // Assert
        Assert.Equal(2, countBeforeDelay);
        Assert.False(completedBeforeDelay);
        Assert.Equal(4, data.Points.Count);
        Assert.Equal([0L, TimeSpan.FromMilliseconds(100).Ticks], events.Select(e => e.Time));
        Assert.All(data.Points.Values, p => { Assert.InRange(p.X, 10, 20); Assert.InRange(p.Y, -10, -5); });
    }

    [Fact]
    public async Task Ошибка_посреди_пакета_сохраняет_все_координаты_и_возвращает_видимость()
    {
        // Arrange
        using var chart = Chart();
        using var data = new PointDataSet(chart, Golden);
        var calls = 0;

        // Act
        var error = await Record.ExceptionAsync(() => new RecalcService().RecalculateAsync(data, 1, Once,
            (point, token) => ++calls == 2 ? throw new DivideByZeroException() : PlusOne(point, token), _ => { }, Token));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(Golden, chart.Points);
        Assert.Empty(data.HiddenKeys);
        Assert.Empty(chart.Frame.HiddenIndices);
    }

    [Fact]
    public async Task Удалённая_во_время_шага_точка_не_восстанавливается_а_новая_не_портится()
    {
        // Arrange
        using var chart = Chart();
        using var data = new PointDataSet(chart, [Golden[0]]);
        var gate = new TaskCompletionSource<PlotPoint>(TaskCreationOptions.RunContinuationsAsynchronously);
        var result = new List<BatchProgress>();
        var service = new RecalcService();
        var run = service.RecalculateAsync(data, 1, new BatchSettings(1, 1, TimeSpan.Zero), (_, _) => gate.Task, result.Add, Token);
        var hiddenAtStart = data.HiddenKeys.Count;

        // Act
        await Task.Run(() => service.RemoveAsync(data, new BatchSettings(1, 1, TimeSpan.Zero), _ => { }, Token), Token);
        await service.AddAsync(data, new BatchSettings(1, 1, TimeSpan.Zero), new AxisRange(10, 20), new AxisRange(10, 20), _ => { }, Token);

        var pointsBeforeRecalculationFinishes = data.Points.ToArray();
        gate.SetResult(new(999, 999, 99));
        await run;

        // Assert
        Assert.Equal(1, hiddenAtStart);
        Assert.Equal(Assert.Single(pointsBeforeRecalculationFinishes), Assert.Single(data.Points));
        Assert.Equal(1, Assert.Single(result).Skipped);
    }

    [Fact]
    public async Task Отмена_долгого_шага_не_публикует_частичный_результат()
    {
        // Arrange
        using var chart = Chart();
        using var data = new PointDataSet(chart, Golden);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var gate = new TaskCompletionSource<PlotPoint>(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = new RecalcService().RecalculateAsync(data, 1, Once, (_, _) => gate.Task, _ => { }, stop.Token);
        var hiddenAtStart = data.HiddenKeys.Count;

        // Act
        stop.Cancel();
        var error = await Record.ExceptionAsync(() => run);
        gate.SetResult(new(999, 999, 99));

        // Assert
        Assert.Equal(3, hiddenAtStart);
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.Equal(Golden, chart.Points);
        Assert.Empty(data.HiddenKeys);
    }

    [Fact]
    public async Task Три_работы_идут_независимо_пока_скрипт_ждёт()
    {
        // Arrange
        using var chart = Chart();
        using var data = new PointDataSet(chart, Golden);
        var gate = new TaskCompletionSource<PlotPoint>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new RecalcService();

        // Act
        var recalc = service.RecalculateAsync(data, 1, new BatchSettings(1, 1, TimeSpan.Zero), (_, _) => gate.Task, _ => { }, Token);
        var add = Task.Run(() => service.AddAsync(data, Once, new AxisRange(10, 20), new AxisRange(10, 20), _ => { }, Token), Token);
        var remove = Task.Run(() => service.RemoveAsync(data, new BatchSettings(1, 1, TimeSpan.Zero), _ => { }, Token), Token);
        await Task.WhenAll(add, remove);

        var recalculationCompletedEarly = recalc.IsCompleted;
        var countWhileRecalculationWaited = data.Points.Count;
        gate.SetResult(new(2, 3, 40));
        await recalc;

        // Assert
        Assert.False(recalculationCompletedEarly);
        Assert.Equal(5, countWhileRecalculationWaited);
        Assert.Empty(chart.Frame.HiddenIndices);
    }

    [Fact]
    public async Task Конкурентное_добавление_соблюдает_лимит_30000()
    {
        // Arrange
        using var chart = Chart();
        using var data = new PointDataSet(chart, Enumerable.Repeat(Golden[0], 29_999).ToArray());
        var service = new RecalcService();

        // Act
        var jobs = Enumerable.Range(0, 4).Select(_ => Task.Run(() => service.AddAsync(data, Once,
            new AxisRange(0, 1), new AxisRange(0, 1), _ => { }, Token), Token));
        await Task.WhenAll(jobs);

        // Assert
        Assert.Equal(30_000, data.Points.Count);
        Assert.Equal(30_000, data.Points.Keys.Distinct().Count());
    }

    [Fact]
    public async Task Пустой_набор_завершает_удаление_и_пересчёт()
    {
        // Arrange
        using var chart = Chart();
        using var data = new PointDataSet(chart);
        var service = new RecalcService();

        // Act
        var removal = await service.RemoveAsync(data, Once, _ => { }, Token);
        var recalculation = await service.RecalculateAsync(data, 1, Once, PlusOne, _ => { }, Token);

        // Assert
        Assert.Equal(0, removal.Batches);
        Assert.Equal(0, recalculation.Batches);
    }

    /// <summary>Проверяет нормализацию C для всего пакета: −1 и 101 превращаются в 0, а 42 сохраняется.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(100.01)]
    public async Task Выход_C_за_шкалу_не_прерывает_пакет(double c)
    {
        // Arrange
        using var chart = Chart();
        using var data = new PointDataSet(chart, Golden);

        // Act
        await new RecalcService().RecalculateAsync(data, 1, Once,
            (point, _) => Task.FromResult(point with { C = c }), _ => { }, Token);

        // Assert
        Assert.All(chart.Points, p => Assert.Equal(0, p.C));
    }

    /// <summary>Ожидает проверяемое состояние с короткими уступками потоку; по истечении предела завершает тест ошибкой.</summary>
    private static async Task Until(Func<bool> condition)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
            await Task.Delay(10, deadline.Token);
    }

    /// <summary>Проверяет запуск работ с заданными N/M и остановку одного слота без остановки другого.</summary>
    [Fact]
    public async Task Команды_открывают_настройки_пакетов_и_останавливаются_независимо()
    {
        // Arrange
        await using var vm = new MainViewModel(new NullFileDialogService(), uiScheduler: ImmediateScheduler.Instance);
        await vm.LoadPointsAsync(Golden);
        vm.RecalcSlot.BatchCount = "10";
        vm.RecalcSlot.BatchSize = "1";
        vm.RecalcSlot.DelayMs = "10000";
        vm.AddSlot.BatchCount = "10";
        vm.AddSlot.BatchSize = "1";
        vm.AddSlot.DelayMs = "10000";
        vm.RemoveSlot.BatchCount = "10";
        vm.RemoveSlot.BatchSize = "1";
        vm.RemoveSlot.DelayMs = "10000";

        // Act
        await vm.RecalculateCommand.Execute();
        await vm.AddCommand.Execute();
        await vm.RemoveCommand.Execute();

        var recalculationStarted = vm.RecalcSlot.IsRunning;
        var additionStarted = vm.AddSlot.IsRunning;
        await vm.RemoveCommand.Execute();
        var removalStillRunning = vm.RemoveSlot.IsRunning;
        var additionStillRunning = vm.AddSlot.IsRunning;
        await vm.StopCommand.Execute();

        // Assert
        Assert.True(recalculationStarted);
        Assert.True(additionStarted);
        Assert.False(removalStillRunning);
        Assert.True(additionStillRunning);
        Assert.False(vm.IsRunning);
        Assert.Empty(vm.Data.HiddenKeys);
    }

    [Fact]
    public async Task Новый_CSV_ждёт_отмены_работ_и_не_получает_старые_значения()
    {
        // Arrange
        await using var vm = new MainViewModel(new NullFileDialogService(), uiScheduler: ImmediateScheduler.Instance);
        await vm.LoadPointsAsync(Golden);
        vm.ScriptText = "while (true) {} return Point(999,999,99);";
        await vm.RecalculateCommand.Execute();
        await Until(() => vm.Data.HiddenKeys.Count > 0);

        // Act
        await vm.LoadPointsAsync([new(7, 7, 7)]);

        // Assert
        Assert.Equal(new PlotPoint(7, 7, 7), Assert.Single(vm.Chart.Points));
        Assert.False(vm.IsRunning);
        Assert.Empty(vm.Chart.Frame.HiddenIndices);
    }

    [Fact]
    public async Task Ошибка_скрипта_показывается_и_не_останавливает_добавление()
    {
        // Arrange
        var log = new MemoryAppLog();
        await using var vm = new MainViewModel(new NullFileDialogService(), uiScheduler: ImmediateScheduler.Instance, log: log);
        await vm.LoadPointsAsync(Golden);
        vm.ScriptText = "throw new InvalidOperationException(\"ошибка пакета\"); return Point(x,y,c);";
        vm.AddSlot.DelayMs = "10000";
        await vm.AddCommand.Execute();

        // Act
        await vm.RecalculateCommand.Execute();
        await Until(() => log.Lines.Any(line => line.Contains("ошибка пакета")));

        // Assert
        Assert.False(vm.RecalcSlot.IsRunning);
        Assert.True(vm.AddSlot.IsRunning);
        Assert.Contains(log.Lines, line => line.Contains("ошибка пакета"));
        Assert.Empty(vm.Data.HiddenKeys);
    }

    [Fact]
    public async Task Некорректный_N_не_запускает_работу()
    {
        // Arrange
        await using var vm = new MainViewModel();
        vm.AddSlot.BatchCount = "0";

        // Act
        await vm.AddCommand.Execute();

        // Assert
        Assert.False(vm.IsRunning);
        Assert.Contains("N и M", vm.Status);
    }
}
