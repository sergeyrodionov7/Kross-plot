using System.Reactive.Threading.Tasks;
using System.Windows.Input;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using CrossPlot.Chart;
using CrossPlot.Services;
using CrossPlot.ViewModels;
using Microsoft.Reactive.Testing;

namespace CrossPlot.Tests;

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

    /// <summary>
    /// Двигает виртуальное время понемногу, пока условие не выполнится. Шаг скрипта идёт в пуле потоков,
    /// и таймер паузы после него ставится чуть позже — сдвиг «одним махом» мог бы его опередить.
    /// </summary>
    private static async Task AdvanceUntil(TestScheduler time, Func<bool> condition, int timeoutMs = 10_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            time.AdvanceBy(TimeSpan.FromMilliseconds(50).Ticks);
            await Task.Delay(10);
        }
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
            events.Select(e => (e.Ms, e.Update.Kind, (int)e.Update.Key)));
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
        Assert.Equal(0, finished[3].Key);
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
    public void Исключение_в_точке_она_остаётся_прежней_пересчёт_идёт_дальше()
    {
        // Таблица краёв этапа 2 (подтверждено в В19): деление на ноль для точки 2 —
        // точка 2 возвращается прежней, ошибка в журнал, пересчёт идёт дальше.
        var time = new TestScheduler();
        var events = new List<PointUpdate>();
        Exception? error = null;
        using var _ = new RecalcService(time).Recalculate(Golden,
                (p, ct) => p.C == 100 ? throw new DivideByZeroException("деление на ноль") : PlusOne(p, ct), Interval)
            .Subscribe(events.Add, e => error = e);

        time.AdvanceBy(TimeSpan.FromMilliseconds(1100).Ticks);

        Assert.Null(error);
        var failed = Assert.Single(events, e => e.Kind == PointUpdateKind.Failed);
        Assert.Equal(1, failed.Key);
        Assert.Equal(Golden[1], failed.Point); // прежние значения
        Assert.StartsWith("Точка №2: деление на ноль", failed.Error);
        Assert.Contains(events, e => e.Kind == PointUpdateKind.Finished && e.Key == 2); // третья точка посчитана
    }

    [Fact]
    public void Зависший_шаг_останавливает_весь_пересчёт_с_номером_точки()
    {
        var time = new TestScheduler();
        Exception? error = null;
        using var _ = new RecalcService(time).Recalculate(Golden,
                (p, ct) => p.C == 100
                    ? throw new CrossPlot.Services.Scripting.ScriptTimeoutException("Шаг скрипта дольше 2 с")
                    : PlusOne(p, ct), Interval)
            .Subscribe(_ => { }, e => error = e);

        time.AdvanceBy(TimeSpan.FromSeconds(2).Ticks);

        var step = Assert.IsType<RecalcStepException>(error);
        Assert.Equal(1, step.Key);
        Assert.StartsWith("Точка №2: Шаг скрипта дольше 2 с", step.Message);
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
    public void Добавить_заданное_число_точек_в_диапазонах_с_задержкой()
    {
        var time = new TestScheduler();
        var added = new List<(long Ms, PlotPoint Point)>();
        var completed = false;
        using var _ = new RecalcService(time).Add(4, new AxisRange(10, 20), new AxisRange(-5, 5), Interval, () => PointsSnapshot.Empty, seed: 1)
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

    /// <summary>Модель главного экрана на виртуальном времени с журналом в памяти.</summary>
    private static (MainViewModel Vm, TestScheduler Time) Model() => Model(new MemoryAppLog());

    /// <summary>
    /// Модель главного экрана: пересчёт и кадры графика идут по виртуальным часам <c>Time</c>,
    /// расчёт панели и возврат в UI-поток — сразу. Журнал — переданный, чтобы проверять записи.
    /// </summary>
    private static (MainViewModel Vm, TestScheduler Time) Model(MemoryAppLog log)
    {
        var time = new TestScheduler();
        var vm = new MainViewModel(new NullFileDialogService(), null,
            new PolygonPointsService(ImmediateScheduler.Instance, ImmediateScheduler.Instance),
            ImmediateScheduler.Instance, new RecalcService(time), log, frameScheduler: time);
        return (vm, time);
    }

    [Fact]
    public async Task Деление_на_ноль_для_точки_2_она_прежняя_ошибка_в_журнале_пересчёт_дальше()
    {
        var log = new MemoryAppLog();
        var (vm, time) = Model(log);
        vm.Chart.Points = Golden;
        // Деление целых на ноль бросает исключение (деление вещественных дало бы бесконечность).
        vm.ScriptText = "if (c == 100) { int zero = 0; int k = 1 / zero; } return Point(x + 1, y, c);";

        await vm.RecalculateCommand.Execute();
        await AdvanceUntil(time, () => vm.Chart.Points[0].X == 2.5);
        await AdvanceUntil(time, () => log.Lines.Any(l => l.Contains("Точка №2"))); // точка 2 падает
        await AdvanceUntil(time, () => vm.Chart.Points[2].X == 1);                         // а точка 3 считается дальше

        Assert.True(vm.IsRunning);
        Assert.Equal(Golden[1], vm.Chart.Points[1]);        // точка 2 прежняя
        Assert.DoesNotContain(1, vm.Chart.HiddenPoints);    // и снова видна
        Assert.Contains(log.Lines, l => l.StartsWith("[ошибка] Точка №2: Ошибка в скрипте: DivideByZeroException"));
        Assert.Contains(log.Lines, l => l.StartsWith("[инфо] Пересчёт запущен: точек 3"));
        await vm.StopCommand.Execute();
    }

    [Fact]
    public async Task Пересчитать_шаблоном_точка_пропадает_на_время_шага_и_возвращается_с_x_плюс_1()
    {
        var (vm, time) = Model();
        vm.Chart.Points = Golden;

        await vm.RecalculateCommand.Execute();   // компиляция шаблона и запуск
        Assert.True(vm.IsRunning);
        // Шаг скрипта идёт в пуле потоков — ждём, пока первая точка досчитается.
        // Изменения точек график применяет пачками раз в кадр по тем же виртуальным часам — двигаем их.
        await AdvanceUntil(time, () => vm.Chart.Points[0].X == 2.5 && vm.Chart.HiddenPoints.Count == 0);

        Assert.Equal(new PlotPoint(2.5, 2, 40), vm.Chart.Points[0]);
        Assert.Empty(vm.Chart.HiddenPoints);
        Assert.Equal("Стоп", vm.RecalcSlot.ButtonText); // пока идёт — кнопка «Пересчитать» стала его «Стоп»
        Assert.True(((ICommand)vm.StopCommand).CanExecute(null));

        await vm.StopCommand.Execute();
        time.AdvanceBy(TimeSpan.FromSeconds(10).Ticks);
        Assert.False(vm.IsRunning);
        Assert.Equal(3.25, vm.Chart.Points[1].X); // до второй точки пересчёт не дошёл: после «Стоп» она прежняя
    }

    [Fact]
    public async Task Стоп_во_время_компиляции_скрипта_пересчёт_не_начинается()
    {
        var (vm, time) = Model();
        vm.Chart.Points = Golden;

        // Execute() — холодный поток: ToTask подписывается, команда запускается, а ждём её позже.
        var run = vm.RecalculateCommand.Execute().ToTask();   // компиляция идёт в фоне
        Assert.True(vm.IsRunning);
        Assert.Equal("Стоп", vm.RecalcSlot.ButtonText); // второй запуск невозможен: кнопка — «Стоп»
        await vm.StopCommand.Execute();
        await run;
        time.AdvanceBy(TimeSpan.FromSeconds(10).Ticks);

        Assert.False(vm.IsRunning);
        Assert.Equal(Golden, vm.Chart.Points);
        Assert.StartsWith("Остановлено", vm.Status);
    }

    [Fact]
    public async Task Ошибка_компиляции_не_запускает_пересчёт()
    {
        var (vm, _) = Model();
        vm.Chart.Points = Golden;
        vm.ScriptText = "return Point(x, y, cc);";

        await vm.RecalculateCommand.Execute();

        Assert.False(vm.IsRunning);
        Assert.StartsWith("Ошибка в скрипте: Строка 1:", vm.Status);
        Assert.NotEmpty(vm.ScriptErrors);
    }

    [Fact]
    public async Task Добавить_точки_появляются_по_одной_в_диапазонах()
    {
        var (vm, time) = Model();
        vm.Chart.Points = Golden;
        vm.AddXFrom = "10"; vm.AddXTo = "20";
        vm.AddYFrom = "-5"; vm.AddYTo = "5,5";
        vm.AddCount = "3";
        vm.AddSlot.DelayMs = "500";

        await vm.AddCommand.Execute();
        time.AdvanceBy(CrossPlotModel.Frame.Ticks); // первая точка — сразу, на графике — с ближайшим кадром
        Assert.Equal(4, vm.Chart.Points.Count);
        Assert.Equal("Стоп", vm.AddSlot.ButtonText);

        time.AdvanceBy((TimeSpan.FromMilliseconds(1000) + CrossPlotModel.Frame).Ticks); // последняя точка — в 1000 мс, на графике — с кадром
        Assert.Equal(6, vm.Chart.Points.Count);
        Assert.All(vm.Chart.Points.Skip(3), p =>
        {
            Assert.InRange(p.X, 10, 20);
            Assert.InRange(p.Y, -5, 5.5);
        });
        Assert.Equal([0L, 1, 2, 3, 4, 5], vm.Chart.PointKeys);
        Assert.False(vm.IsRunning);
        Assert.StartsWith("Добавление: готово", vm.Status);
    }

    [Theory]
    [InlineData("0", "3", "Сколько добавить: число от 1 до 30000")]
    [InlineData("30001", "3", "Сколько добавить: число от 1 до 30000")]
    [InlineData("10", "x", "Добавить: задержка — целое число миллисекунд")]
    public async Task Неверный_ввод_для_Добавить_понятное_сообщение(string count, string delay, string expected)
    {
        var (vm, _) = Model();
        vm.AddCount = count;
        vm.AddSlot.DelayMs = delay;

        await vm.AddCommand.Execute();

        Assert.StartsWith(expected, vm.Status);
        Assert.False(vm.IsRunning);
    }

    [Fact]
    public async Task Диапазон_от_больше_до_не_принимается()
    {
        var (vm, _) = Model();
        vm.AddXFrom = "50"; vm.AddXTo = "10";

        await vm.AddCommand.Execute();

        Assert.Equal("Диапазон X: «от» должно быть меньше «до»", vm.Status);
    }

    [Fact]
    public async Task Три_работы_идут_одновременно_каждая_со_своей_задержкой()
    {
        var (vm, time) = Model();
        vm.Chart.Points = Golden;
        await vm.RecalculateCommand.Execute();
        await AdvanceUntil(time, () => vm.Chart.Points[0].X == 2.5);

        vm.AddCount = "2"; vm.AddSlot.DelayMs = "300";
        vm.RemoveCount = "2"; vm.RemoveSlot.DelayMs = "1000";

        await vm.AddCommand.Execute();
        await vm.RemoveCommand.Execute();
        Assert.True(vm.RecalcSlot.IsRunning);
        Assert.True(vm.AddSlot.IsRunning);
        Assert.True(vm.RemoveSlot.IsRunning);

        time.AdvanceBy(TimeSpan.FromMilliseconds(2000).Ticks);

        Assert.Equal(3, vm.Chart.Points.Count);          // 3 + 2 − 2
        Assert.Equal(3, vm.Chart.PointKeys.Distinct().Count());
        Assert.True(vm.RecalcSlot.IsRunning); // add/remove закончились, пересчёт не остановился
        await vm.StopCommand.Execute();
        Assert.False(vm.IsRunning);
    }

    [Fact]
    public async Task Добавленная_во_время_пересчёта_точка_попадает_в_следующий_круг()
    {
        var (vm, time) = Model();
        vm.Chart.Points = Golden;
        await vm.RecalculateCommand.Execute();
        await AdvanceUntil(time, () => vm.Chart.Points[0].X == 2.5);

        vm.AddCount = "1";
        vm.AddSlot.DelayMs = "300";
        await vm.AddCommand.Execute();
        await AdvanceUntil(time, () => vm.Chart.Points.Count == 4);
        var added = vm.Chart.Points[3];

        await AdvanceUntil(time, () => vm.Chart.Points[3].X == added.X + 1);
        Assert.Equal(3, vm.Chart.PointKeys[3]);

        await vm.StopCommand.Execute();
    }

    [Fact]
    public async Task Добавить_останавливается_на_пределе_30000_без_лишней_точки()
    {
        var (vm, time) = Model();
        vm.Chart.Points = Enumerable.Range(0, CrossPlotModel.MaxPoints).Select(i => new PlotPoint(i, i, 50)).ToArray();
        vm.AddCount = "1";
        await vm.AddCommand.Execute();
        await AdvanceUntil(time, () => !vm.AddSlot.IsRunning);

        Assert.Equal(CrossPlotModel.MaxPoints, vm.Chart.Points.Count);
        Assert.StartsWith($"Добавление: достигнут предел {CrossPlotModel.MaxPoints} точек — добавление остановлено (задержка 300 мс)", vm.Status);
    }

    [Fact]
    public async Task Стоп_одной_работы_не_трогает_другую()
    {
        var log = new MemoryAppLog();
        var (vm, time) = Model(log);
        vm.Chart.Points = Golden;
        await vm.RecalculateCommand.Execute();
        await AdvanceUntil(time, () => vm.Chart.Points[0].X == 2.5);
        vm.AddCount = "100"; vm.AddSlot.DelayMs = "500";
        vm.RemoveCount = "100"; vm.RemoveSlot.DelayMs = "500";
        await vm.AddCommand.Execute();
        await vm.RemoveCommand.Execute();
        time.AdvanceBy(TimeSpan.FromMilliseconds(600).Ticks);

        await vm.RecalculateCommand.Execute(); // останавливаем только пересчёт

        Assert.False(vm.RecalcSlot.IsRunning);
        Assert.True(vm.AddSlot.IsRunning);
        Assert.True(vm.RemoveSlot.IsRunning);
        Assert.True(vm.IsRunning);
        Assert.Contains(log.Lines, l => l.Contains("Пересчитать: остановлено (задержка 500 мс)"));
        await vm.StopCommand.Execute(); // «Стоп всё»
        Assert.False(vm.IsRunning);
        Assert.Contains(log.Lines, l => l.Contains("Добавить: остановлено (задержка 500 мс)"));
        Assert.Contains(log.Lines, l => l.Contains("Удалить: остановлено (задержка 500 мс)"));
    }

    [Fact]
    public async Task Удалить_на_пустом_наборе_останавливается_с_сообщением()
    {
        var (vm, time) = Model();
        vm.Chart.Points = [new PlotPoint(1, 1, 1)];
        vm.RemoveCount = "5"; vm.RemoveSlot.DelayMs = "100";

        await vm.RemoveCommand.Execute();
        time.AdvanceBy(TimeSpan.FromMilliseconds(500).Ticks);

        Assert.Empty(vm.Chart.Points);
        Assert.False(vm.RemoveSlot.IsRunning);
        Assert.StartsWith("Удаление: точек не осталось", vm.Status);
    }

    // --- Работа как источник асинхронного входа графика (T20) ---

    [Fact]
    public void События_работы_превращаются_в_изменения_точек()
    {
        var p = new PlotPoint(1, 2, 3);

        Assert.Equal([new PointChange.HideKey(4)], MainViewModel.ToChanges(new PointUpdate(PointUpdateKind.Started, 4, p)));
        Assert.Equal([new PointChange.UpdateKey(4, p), new PointChange.ShowKey(4)],
            MainViewModel.ToChanges(new PointUpdate(PointUpdateKind.Finished, 4, p)));
        Assert.Equal([new PointChange.ShowKey(4)], MainViewModel.ToChanges(new PointUpdate(PointUpdateKind.Failed, 4, p, "ошибка")));
        Assert.Equal([new PointChange.Add(p)], MainViewModel.ToChanges(new PointUpdate(PointUpdateKind.Added, -1, p)));
        Assert.Equal([new PointChange.RemoveKey(4)], MainViewModel.ToChanges(new PointUpdate(PointUpdateKind.Removed, 4, p)));
        Assert.Empty(MainViewModel.ToChanges(new PointUpdate(PointUpdateKind.Stopped, -1, p, "конец")));
    }

    [Fact]
    public void Отклонённое_графиком_изменение_пишется_в_журнал()
    {
        var log = new MemoryAppLog();
        var (vm, time) = Model(log);
        vm.Chart.Points = Golden;

        vm.Chart.Connect(Observable.Return<PointChange>(new PointChange.Update(99, new PlotPoint(0, 0, 0))));
        time.AdvanceBy(CrossPlotModel.Frame.Ticks);

        Assert.Equal(Golden, vm.Chart.Points);
        Assert.Contains(log.Lines, l => l.StartsWith("[ошибка] Изменение точек отклонено: нет точки с номером 99"));
    }

    [Fact]
    public void Удалённый_ключ_пишется_в_журнал_как_ожидаемая_гонка()
    {
        var log = new MemoryAppLog();
        var (vm, time) = Model(log);
        vm.Chart.Points = Golden;
        var source = new Subject<PointChange>();
        vm.Chart.Connect(source);
        source.OnNext(new PointChange.RemoveKey(0));
        source.OnNext(new PointChange.UpdateKey(0, new PlotPoint(101, 101, 50)));
        time.AdvanceBy(CrossPlotModel.Frame.Ticks);

        Assert.Equal(Golden.Skip(1), vm.Chart.Points);
        Assert.Contains(log.Lines, l => l.StartsWith("[инфо] Изменение пропущено: нет точки с ключом 0"));
    }

    /// <summary>Диалог-заглушка: «пользователь открыл» файл с двумя точками.</summary>
    private sealed class TwoPointsFile : IFileDialogService
    {
        /// <summary>Отдаёт файл с точками (7; 7; 7) и (8; 8; 8).</summary>
        public Task<Stream?> OpenCsvAsync() => Task.FromResult<Stream?>(new MemoryStream("7;7;7\n8;8;8\n"u8.ToArray()));

        /// <summary>Сохранение в этих тестах не нужно: как будто диалог закрыли.</summary>
        public Task<Stream?> SaveCsvAsync() => Task.FromResult<Stream?>(null);
    }

    [Fact]
    public async Task Загрузка_файла_посреди_добавления_останавливает_его_старые_точки_не_добавляются()
    {
        var time = new TestScheduler();
        var vm = new MainViewModel(new TwoPointsFile(), null,
            new PolygonPointsService(ImmediateScheduler.Instance, ImmediateScheduler.Instance),
            ImmediateScheduler.Instance, new RecalcService(time), frameScheduler: time);
        vm.AddCount = "100";
        await vm.AddCommand.Execute();
        time.AdvanceBy(TimeSpan.FromMilliseconds(1100).Ticks);
        Assert.True(vm.IsRunning);

        await vm.OpenCsvCommand.Execute();
        time.AdvanceBy(TimeSpan.FromSeconds(30).Ticks);

        Assert.False(vm.IsRunning);
        Assert.Equal([new PlotPoint(7, 7, 7), new PlotPoint(8, 8, 8)], vm.Chart.Points);
        Assert.Null(vm.Chart.XRange); // оси снова по данным нового файла
    }

    [Fact]
    public async Task Сортировка_панели_держится_пока_точки_обновляются()
    {
        var (vm, _) = Model();
        vm.Chart.Points = [new(1, 1, 50), new(2, 2, 10), new(3, 3, 90)];
        vm.Chart.Polygons = [new PlotPolygon("A", [new(0, 0), new(10, 0), new(10, 10), new(0, 10)], Avalonia.Media.Colors.Red)];
        await vm.SortByCommand.Execute(CrossPlot.ViewModels.PanelColumn.C);
        Assert.Equal([2, 1, 3], vm.PanelRows.Select(r => r.Number));

        // Пересчёт поменял C у точки 3 — порядок пересчитывается по тому же столбцу, а не сбрасывается.
        vm.Chart.Points = [new(1, 1, 50), new(2, 2, 10), new(3, 3, 5)];

        Assert.Equal([3, 2, 1], vm.PanelRows.Select(r => r.Number));
        Assert.Equal(CrossPlot.ViewModels.PanelColumn.C, vm.SortColumn);
    }
}
