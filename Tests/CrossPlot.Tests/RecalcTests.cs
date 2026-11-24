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

    /// <summary>Проверяемый сценарий: Пакеты без повторов остаток завершает пересчёт.</summary>
    [Fact]
    public async Task Пакеты_без_повторов_остаток_завершает_пересчёт()
    {
        using var chart = Chart();
        using var data = new PointDataSet(chart, Golden);
        var events = new List<BatchProgress>();
        var result = await new RecalcService().RecalculateAsync(data, 1,
            new BatchSettings(10, 2, TimeSpan.Zero), PlusOne, events.Add, Token, seed: 1);
        Assert.Equal(2, result.Batches);
        Assert.Equal([2, 1], events.Select(progress => progress.Applied));
        Assert.Equal(Golden.Select(point => point.X + 1), chart.Points.Select(point => point.X));
        Assert.Empty(chart.Frame.HiddenIndices);
    }

    /// <summary>Проверяемый сценарий: Первый пакет сразу пауза только между пакетами.</summary>
    [Fact]
    public async Task Первый_пакет_сразу_пауза_только_между_пакетами()
    {
        using var chart = Chart();
        using var data = new PointDataSet(chart);
        var time = new TestScheduler();
        var events = new ConcurrentQueue<(long Time, BatchProgress Progress)>();
        var run = new RecalcService(time).AddAsync(data, new BatchSettings(2, 2, TimeSpan.FromMilliseconds(100)),
            new AxisRange(10, 20), new AxisRange(-10, -5), p => events.Enqueue((time.Clock, p)), Token, seed: 1);
        Assert.Equal(2, data.Points.Count);
        Assert.False(run.IsCompleted);
        time.AdvanceBy(TimeSpan.FromMilliseconds(100).Ticks);
        await run.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.Equal(4, data.Points.Count);
        Assert.Equal([0L, TimeSpan.FromMilliseconds(100).Ticks], events.Select(e => e.Time));
        Assert.All(data.Points.Values, p => { Assert.InRange(p.X, 10, 20); Assert.InRange(p.Y, -10, -5); });
    }

    /// <summary>Проверяемый сценарий: Ошибка посреди пакета сохраняет все координаты и возвращает видимость.</summary>
    [Fact]
    public async Task Ошибка_посреди_пакета_сохраняет_все_координаты_и_возвращает_видимость()
    {
        using var chart = Chart();
        using var data = new PointDataSet(chart, Golden);
        var calls = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => new RecalcService().RecalculateAsync(data, 1, Once,
            (point, token) => ++calls == 2 ? throw new DivideByZeroException() : PlusOne(point, token), _ => { }, Token));
        Assert.Equal(Golden, chart.Points);
        Assert.Empty(data.HiddenKeys);
        Assert.Empty(chart.Frame.HiddenIndices);
    }

    /// <summary>Проверяемый сценарий: Удалённая во время шага точка не восстанавливается а новая не портится.</summary>
    [Fact]
    public async Task Удалённая_во_время_шага_точка_не_восстанавливается_а_новая_не_портится()
    {
        using var chart = Chart();
        using var data = new PointDataSet(chart, [Golden[0]]);
        var gate = new TaskCompletionSource<PlotPoint>(TaskCreationOptions.RunContinuationsAsynchronously);
        var result = new List<BatchProgress>();
        var service = new RecalcService();
        var run = service.RecalculateAsync(data, 1, new BatchSettings(1, 1, TimeSpan.Zero), (_, _) => gate.Task, result.Add, Token);
        Assert.Single(data.HiddenKeys);
        await Task.Run(() => service.RemoveAsync(data, new BatchSettings(1, 1, TimeSpan.Zero), _ => { }, Token), Token);
        await service.AddAsync(data, new BatchSettings(1, 1, TimeSpan.Zero), new AxisRange(10, 20), new AxisRange(10, 20), _ => { }, Token);
        var newPoint = Assert.Single(data.Points);
        gate.SetResult(new(999, 999, 99));
        await run;
        Assert.Equal(newPoint, Assert.Single(data.Points));
        Assert.Equal(1, Assert.Single(result).Skipped);
    }

    /// <summary>Проверяемый сценарий: Отмена долгого шага не публикует частичный результат.</summary>
    [Fact]
    public async Task Отмена_долгого_шага_не_публикует_частичный_результат()
    {
        using var chart = Chart();
        using var data = new PointDataSet(chart, Golden);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var gate = new TaskCompletionSource<PlotPoint>(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = new RecalcService().RecalculateAsync(data, 1, Once, (_, _) => gate.Task, _ => { }, stop.Token);
        Assert.Equal(3, data.HiddenKeys.Count);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        gate.SetResult(new(999, 999, 99));
        Assert.Equal(Golden, chart.Points);
        Assert.Empty(data.HiddenKeys);
    }

    /// <summary>Проверяемый сценарий: Три работы идут независимо пока скрипт ждёт.</summary>
    [Fact]
    public async Task Три_работы_идут_независимо_пока_скрипт_ждёт()
    {
        using var chart = Chart();
        using var data = new PointDataSet(chart, Golden);
        var gate = new TaskCompletionSource<PlotPoint>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new RecalcService();
        var recalc = service.RecalculateAsync(data, 1, new BatchSettings(1, 1, TimeSpan.Zero), (_, _) => gate.Task, _ => { }, Token);
        var add = Task.Run(() => service.AddAsync(data, Once, new AxisRange(10, 20), new AxisRange(10, 20), _ => { }, Token), Token);
        var remove = Task.Run(() => service.RemoveAsync(data, new BatchSettings(1, 1, TimeSpan.Zero), _ => { }, Token), Token);
        await Task.WhenAll(add, remove);
        Assert.False(recalc.IsCompleted);
        Assert.Equal(5, data.Points.Count);
        gate.SetResult(new(2, 3, 40));
        await recalc;
        Assert.Empty(chart.Frame.HiddenIndices);
    }

    /// <summary>Проверяемый сценарий: Конкурентное добавление соблюдает лимит 30000.</summary>
    [Fact]
    public async Task Конкурентное_добавление_соблюдает_лимит_30000()
    {
        using var chart = Chart();
        using var data = new PointDataSet(chart, Enumerable.Repeat(Golden[0], 29_999).ToArray());
        var service = new RecalcService();
        var jobs = Enumerable.Range(0, 4).Select(_ => Task.Run(() => service.AddAsync(data, Once,
            new AxisRange(0, 1), new AxisRange(0, 1), _ => { }, Token), Token));
        await Task.WhenAll(jobs);
        Assert.Equal(30_000, data.Points.Count);
        Assert.Equal(30_000, data.Points.Keys.Distinct().Count());
    }

    /// <summary>Проверяемый сценарий: Пустой набор завершает удаление и пересчёт.</summary>
    [Fact]
    public async Task Пустой_набор_завершает_удаление_и_пересчёт()
    {
        using var chart = Chart();
        using var data = new PointDataSet(chart);
        var service = new RecalcService();
        Assert.Equal(0, (await service.RemoveAsync(data, Once, _ => { }, Token)).Batches);
        Assert.Equal(0, (await service.RecalculateAsync(data, 1, Once, PlusOne, _ => { }, Token)).Batches);
    }

    /// <summary>Проверяет нормализацию C для всего пакета: −1 и 101 превращаются в 0, а 42 сохраняется.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(100.01)]
    public async Task Выход_C_за_шкалу_не_прерывает_пакет(double c)
    {
        using var chart = Chart();
        using var data = new PointDataSet(chart, Golden);
        await new RecalcService().RecalculateAsync(data, 1, Once,
            (point, _) => Task.FromResult(point with { C = c }), _ => { }, Token);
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
        await vm.RecalculateCommand.Execute();
        await vm.AddCommand.Execute();
        await vm.RemoveCommand.Execute();
        Assert.True(vm.RecalcSlot.IsRunning);
        Assert.True(vm.AddSlot.IsRunning);
        await vm.RemoveCommand.Execute();
        Assert.False(vm.RemoveSlot.IsRunning);
        Assert.True(vm.AddSlot.IsRunning);
        await vm.StopCommand.Execute();
        Assert.False(vm.IsRunning);
        Assert.Empty(vm.Data.HiddenKeys);
    }

    /// <summary>Проверяемый сценарий: Новый CSV ждёт отмены работ и не получает старые значения.</summary>
    [Fact]
    public async Task Новый_CSV_ждёт_отмены_работ_и_не_получает_старые_значения()
    {
        await using var vm = new MainViewModel(new NullFileDialogService(), uiScheduler: ImmediateScheduler.Instance);
        await vm.LoadPointsAsync(Golden);
        vm.ScriptText = "while (true) {} return Point(999,999,99);";
        await vm.RecalculateCommand.Execute();
        await Until(() => vm.Data.HiddenKeys.Count > 0);
        await vm.LoadPointsAsync([new(7, 7, 7)]);
        Assert.Equal(new PlotPoint(7, 7, 7), Assert.Single(vm.Chart.Points));
        Assert.False(vm.IsRunning);
        Assert.Empty(vm.Chart.Frame.HiddenIndices);
    }

    /// <summary>Проверяемый сценарий: Ошибка скрипта показывается и не останавливает добавление.</summary>
    [Fact]
    public async Task Ошибка_скрипта_показывается_и_не_останавливает_добавление()
    {
        var log = new MemoryAppLog();
        await using var vm = new MainViewModel(new NullFileDialogService(), uiScheduler: ImmediateScheduler.Instance, log: log);
        await vm.LoadPointsAsync(Golden);
        vm.ScriptText = "throw new InvalidOperationException(\"ошибка пакета\"); return Point(x,y,c);";
        vm.AddSlot.DelayMs = "10000";
        await vm.AddCommand.Execute();
        await vm.RecalculateCommand.Execute();
        await Until(() => log.Lines.Any(line => line.Contains("ошибка пакета")));
        Assert.False(vm.RecalcSlot.IsRunning);
        Assert.True(vm.AddSlot.IsRunning);
        Assert.Contains(log.Lines, line => line.Contains("ошибка пакета"));
        Assert.Empty(vm.Data.HiddenKeys);
    }

    /// <summary>Проверяемый сценарий: Некорректный N не запускает работу.</summary>
    [Fact]
    public async Task Некорректный_N_не_запускает_работу()
    {
        await using var vm = new MainViewModel();
        vm.AddSlot.BatchCount = "0";
        await vm.AddCommand.Execute();
        Assert.False(vm.IsRunning);
        Assert.Contains("N и M", vm.Status);
    }
}
