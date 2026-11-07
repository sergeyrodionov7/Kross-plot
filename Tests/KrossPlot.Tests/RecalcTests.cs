using System.Reactive.Concurrency;
using System.Reactive.Linq;
using KrossPlot.Chart;
using KrossPlot.Services;
using KrossPlot.ViewModels;
using Microsoft.Reactive.Testing;

namespace KrossPlot.Tests;

/// <summary>
/// «Пересчитать» и «Пересоздать» (задачи T13, T14, история US-5, сценарии 1–3).
/// Время виртуальное (TestScheduler): интервал 500 мс проверяется без настоящего ожидания.
/// </summary>
public class RecalcTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);

    // Эталон этапа 2: пересчёт x' = x + 1.
    private static Task<PlotPoint> PlusOne(PlotPoint p, CancellationToken _) => Task.FromResult(p with { X = p.X + 1 });

    private static readonly PlotPoint[] Golden = [new(1.5, 2, 40), new(3.25, -1, 100), new(0, 0, 0)];

    /// <summary>
    /// Ждёт условия, не занимая поток теста: xUnit 3 возвращает продолжения задач в поток теста,
    /// и блокирующее ожидание (SpinWait) не дало бы им выполниться.
    /// </summary>
    private static async Task Until(Func<bool> condition, int timeoutMs = 10_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(10);
        Assert.True(condition(), "условие не выполнилось вовремя");
    }

    [Fact]
    public void Точки_по_одной_Started_затем_Finished_и_интервал_между_точками()
    {
        var time = new TestScheduler();
        var events = new List<(long Ms, PointUpdate Update)>();
        using var _ = new RecalcService(time).Recalculate(Golden, PlusOne, Interval)
            .Subscribe(u => events.Add((time.Clock / TimeSpan.TicksPerMillisecond, u)));

        time.AdvanceBy(TimeSpan.FromMilliseconds(1100).Ticks);

        Assert.Equal(
            [
                (0L, PointUpdateKind.Started, 0), (0L, PointUpdateKind.Finished, 0),
                (500L, PointUpdateKind.Started, 1), (500L, PointUpdateKind.Finished, 1),
                (1000L, PointUpdateKind.Started, 2), (1000L, PointUpdateKind.Finished, 2),
            ],
            events.Select(e => (e.Ms, e.Update.Kind, e.Update.Index)));
        Assert.Equal(new PlotPoint(2.5, 2, 40), events[1].Update.Point);
    }

    [Fact]
    public void После_последней_точки_снова_первая_уже_с_новыми_значениями()
    {
        var time = new TestScheduler();
        var finished = new List<PointUpdate>();
        using var _ = new RecalcService(time).Recalculate(Golden, PlusOne, Interval)
            .Where(u => u.Kind == PointUpdateKind.Finished).Subscribe(finished.Add);

        time.AdvanceBy(TimeSpan.FromMilliseconds(1600).Ticks);

        Assert.Equal(4, finished.Count);
        Assert.Equal(0, finished[3].Index);
        Assert.Equal(3.5, finished[3].Point.X); // 1,5 → 2,5 → 3,5
    }

    [Fact]
    public async Task Точка_скрыта_пока_считается_долгий_шаг()
    {
        var time = new TestScheduler();
        var gate = new TaskCompletionSource<PlotPoint>();
        var events = new List<PointUpdate>();
        using var _ = new RecalcService(time).Recalculate(Golden, (_, _) => gate.Task, Interval).Subscribe(events.Add);

        time.AdvanceBy(TimeSpan.FromSeconds(5).Ticks);
        Assert.Equal([PointUpdateKind.Started], events.Select(e => e.Kind)); // шаг идёт — следующей точки нет

        gate.SetResult(new PlotPoint(9, 9, 9));
        await Until(() => events.Count == 2);
        Assert.Equal(PointUpdateKind.Finished, events[1].Kind);
    }

    [Fact]
    public void Ошибка_шага_останавливает_пересчёт_с_номером_точки()
    {
        var time = new TestScheduler();
        Exception? error = null;
        using var _ = new RecalcService(time).Recalculate(Golden,
                (p, _) => p.C == 100 ? throw new InvalidOperationException("плохая точка") : Task.FromResult(p), Interval)
            .Subscribe(_ => { }, e => error = e);

        time.AdvanceBy(TimeSpan.FromSeconds(2).Ticks);

        var step = Assert.IsType<RecalcStepException>(error);
        Assert.Equal(1, step.Index);
        Assert.StartsWith("Точка №2: плохая точка", step.Message);
    }

    [Fact]
    public async Task Отписка_останавливает_и_отменяет_идущий_шаг()
    {
        var time = new TestScheduler();
        var cancelled = false;
        var subscription = new RecalcService(time).Recalculate(Golden, async (p, ct) =>
        {
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { cancelled = true; throw; }
            return p;
        }, Interval).Subscribe(_ => { });

        subscription.Dispose();

        await Until(() => cancelled);
    }

    [Fact]
    public void Пересоздать_заданное_число_точек_в_диапазонах_с_интервалом()
    {
        var time = new TestScheduler();
        var added = new List<(long Ms, PlotPoint Point)>();
        var completed = false;
        using var _ = new RecalcService(time).Recreate(4, new AxisRange(10, 20), new AxisRange(-5, 5), Interval, seed: 1)
            .Subscribe(u => added.Add((time.Clock / TimeSpan.TicksPerMillisecond, u.Point)), () => completed = true);

        time.AdvanceBy(TimeSpan.FromSeconds(5).Ticks);

        Assert.True(completed);
        Assert.Equal([0L, 500L, 1000L, 1500L], added.Select(a => a.Ms));
        Assert.All(added, a =>
        {
            Assert.InRange(a.Point.X, 10, 20);
            Assert.InRange(a.Point.Y, -5, 5);
            Assert.InRange(a.Point.C, 0, 100);
        });
    }

    // --- Модель представления ---

    private static (MainViewModel Vm, TestScheduler Time) Model()
    {
        var time = new TestScheduler();
        var vm = new MainViewModel(new NullFileDialogService(), null,
            new PolygonPointsService(ImmediateScheduler.Instance, ImmediateScheduler.Instance),
            ImmediateScheduler.Instance, new RecalcService(time));
        return (vm, time);
    }

    [Fact]
    public async Task Пересчитать_шаблоном_точка_пропадает_на_время_шага_и_возвращается_с_x_плюс_1()
    {
        var (vm, time) = Model();
        vm.Points = Golden;

        await vm.RecalculateCommand.ExecuteAsync(null);   // компиляция шаблона и запуск
        Assert.True(vm.IsRunning);
        // Шаг скрипта идёт в пуле потоков — ждём, пока первая точка досчитается.
        await Until(() => vm.Points[0].X == 2.5 && vm.HiddenPoints.Count == 0);

        Assert.Equal(new PlotPoint(2.5, 2, 40), vm.Points[0]);
        Assert.Empty(vm.HiddenPoints);
        Assert.False(vm.RecalculateCommand.CanExecute(null));
        Assert.True(vm.StopCommand.CanExecute(null));

        vm.StopCommand.Execute(null);
        time.AdvanceBy(TimeSpan.FromSeconds(10).Ticks);
        Assert.False(vm.IsRunning);
        Assert.Equal(3.25, vm.Points[1].X); // до второй точки пересчёт не дошёл: после «Стоп» она прежняя
    }

    [Fact]
    public async Task Стоп_во_время_компиляции_скрипта_пересчёт_не_начинается()
    {
        var (vm, time) = Model();
        vm.Points = Golden;

        var run = vm.RecalculateCommand.ExecuteAsync(null);   // компиляция идёт в фоне
        Assert.True(vm.IsRunning);
        Assert.False(vm.RecalculateCommand.CanExecute(null)); // второй раз нажать нельзя
        vm.StopCommand.Execute(null);
        await run;
        time.AdvanceBy(TimeSpan.FromSeconds(10).Ticks);

        Assert.False(vm.IsRunning);
        Assert.Equal(Golden, vm.Points);
        Assert.StartsWith("Остановлено", vm.Status);
    }

    [Fact]
    public async Task Ошибка_компиляции_не_запускает_пересчёт()
    {
        var (vm, _) = Model();
        vm.Points = Golden;
        vm.ScriptText = "return Point(x, y, cc);";

        await vm.RecalculateCommand.ExecuteAsync(null);

        Assert.False(vm.IsRunning);
        Assert.StartsWith("Ошибка в скрипте: Строка 1:", vm.Status);
        Assert.NotEmpty(vm.ScriptErrors);
    }

    [Fact]
    public void Пересоздать_точки_появляются_по_одной_оси_по_введённым_диапазонам()
    {
        var (vm, time) = Model();
        vm.Points = Golden;
        vm.RecreateXFrom = "10"; vm.RecreateXTo = "20";
        vm.RecreateYFrom = "-5"; vm.RecreateYTo = "5,5";
        vm.RecreateCount = "3";

        vm.RecreateCommand.Execute(null);
        time.AdvanceBy(TimeSpan.FromMilliseconds(1).Ticks); // виртуальное время выполняет и действия «на сейчас» только при сдвиге
        Assert.Single(vm.Points); // первая — сразу
        Assert.Equal(new AxisRange(10, 20), vm.XRange);
        Assert.Equal(new AxisRange(-5, 5.5), vm.YRange);

        time.AdvanceBy(TimeSpan.FromMilliseconds(1000).Ticks);
        Assert.Equal(3, vm.Points.Count);
        Assert.False(vm.IsRunning);
        Assert.StartsWith("Пересоздание: готово", vm.Status);
    }

    [Theory]
    [InlineData("0", "3", "Число точек — от 1 до 30000")]
    [InlineData("30001", "3", "Число точек — от 1 до 30000")]
    [InlineData("10", "x", "Интервал — целое число миллисекунд")]
    public void Неверный_ввод_для_Пересоздать_понятное_сообщение(string count, string interval, string expected)
    {
        var (vm, _) = Model();
        vm.RecreateCount = count;
        vm.IntervalMs = interval;

        vm.RecreateCommand.Execute(null);

        Assert.StartsWith(expected, vm.Status);
        Assert.False(vm.IsRunning);
    }

    [Fact]
    public void Диапазон_от_больше_до_не_принимается()
    {
        var (vm, _) = Model();
        vm.RecreateXFrom = "50"; vm.RecreateXTo = "10";

        vm.RecreateCommand.Execute(null);

        Assert.Equal("Диапазон X: «от» должно быть меньше «до»", vm.Status);
    }

    [Fact]
    public void Пересоздать_во_время_пересоздания_останавливает_прежнее()
    {
        var (vm, time) = Model();
        vm.RecreateCount = "100";
        vm.RecreateCommand.Execute(null);
        time.AdvanceBy(TimeSpan.FromMilliseconds(1000).Ticks); // 3 точки

        vm.StopCommand.Execute(null);
        vm.RecreateCount = "2";
        Assert.True(vm.RecreateCommand.CanExecute(null));
        vm.RecreateCommand.Execute(null);
        time.AdvanceBy(TimeSpan.FromSeconds(60).Ticks);

        Assert.Equal(2, vm.Points.Count); // от первой работы ничего не добавилось
    }
}
