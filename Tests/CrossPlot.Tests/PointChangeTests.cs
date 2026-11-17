using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using CrossPlot.Chart;
using CrossPlot.Services;
using CrossPlot.ViewModels;
using Microsoft.Reactive.Testing;

namespace CrossPlot.Tests;

/// <summary>
/// Асинхронный вход точек (T19, US-7, сценарии 1–4) по таблице контракта этапа 3.
/// Кадр (16 мс) отсчитывают виртуальные часы TestScheduler — без настоящего ожидания.
/// </summary>
[Collection(RealTimeCollection.Name)]
public class PointChangeTests
{
    private static readonly long FrameTicks = CrossPlotModel.Frame.Ticks;

    /// <summary>Модель графика на виртуальных часах кадров: собирает отказы и считает, сколько раз сообщалось об изменении Points.</summary>
    private sealed class Setup : IDisposable
    {
        /// <summary>Виртуальные часы кадров: время идёт, только когда тест его двигает.</summary>
        public TestScheduler Time { get; } = new();
        /// <summary>Проверяемая модель графика.</summary>
        public CrossPlotModel Model { get; }
        /// <summary>Все отклонённые изменения в порядке появления.</summary>
        public List<PointChangeRejected> Rejected { get; } = [];
        /// <summary>Сколько раз модель сообщила об изменении Points.</summary>
        public int PointsNotifications { get; private set; }

        /// <summary>Создаёт модель; <paramref name="ui"/> — куда она возвращает результаты (по умолчанию сразу, в том же потоке).</summary>
        public Setup(IScheduler? ui = null)
        {
            Model = new CrossPlotModel(new PolygonPointsService(ImmediateScheduler.Instance, ImmediateScheduler.Instance),
                ui ?? ImmediateScheduler.Instance, Time);
            Model.Rejected.Subscribe(Rejected.Add);
            Model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CrossPlotModel.Points))
                    PointsNotifications++;
            };
        }

        /// <summary>Сдвигает часы на один кадр: модель применяет накопленную пачку изменений.</summary>
        public void NextFrame() => Time.AdvanceBy(FrameTicks);

        /// <summary>Обнуляет счётчик уведомлений перед проверяемым шагом.</summary>
        public void ResetNotifications() => PointsNotifications = 0;

        /// <summary>Отключает модель от источников.</summary>
        public void Dispose() => Model.Dispose();
    }

    /// <summary>Короткая запись точки для тестов: X = Y = <paramref name="x"/>, C по умолчанию 50.</summary>
    private static PlotPoint P(double x, double c = 50) => new(x, x, c);

    [Fact]
    public void Изменения_за_кадр_применяются_одной_пачкой_в_порядке_подачи()
    {
        using var s = new Setup();
        var source = new Subject<PointChange>();
        s.Model.Connect(source);

        source.OnNext(new PointChange.Add(P(1)));
        source.OnNext(new PointChange.Add(P(2)));
        source.OnNext(new PointChange.Update(0, P(10)));
        Assert.Empty(s.Model.Points); // до конца кадра ничего не применено

        s.NextFrame();

        Assert.Equal([P(10), P(2)], s.Model.Points);
        Assert.Equal(1, s.PointsNotifications); // одна пачка — одно уведомление, одна перерисовка
    }

    [Fact]
    public void Тысячи_изменений_в_секунду_ни_одно_не_теряется_пачек_не_больше_кадров()
    {
        using var s = new Setup();
        s.Model.Points = Enumerable.Range(0, 30_000).Select(i => P(i, 0)).ToArray();
        s.ResetNotifications();
        var source = new Subject<PointChange>();
        s.Model.Connect(source);

        // 1000 изменений за секунду: по одному каждую миллисекунду.
        for (var i = 0; i < 1000; i++)
        {
            source.OnNext(new PointChange.Update(i * 30, P(i * 30, 100)));
            s.Time.AdvanceBy(TimeSpan.FromMilliseconds(1).Ticks);
        }
        s.NextFrame();

        Assert.Equal(1000, s.Model.Points.Count(p => p.C == 100));
        Assert.InRange(s.PointsNotifications, 1, 1000 / 16 + 2); // примерно 63 кадра, а не 1000 перерисовок
    }

    [Fact]
    public async Task Изменения_с_другого_потока_доходят_до_модели()
    {
        // Здесь настоящие часы кадров и пул потоков; «UI-поток» — немедленный, поэтому пачки применяются в потоке таймера.
        using var model = new CrossPlotModel(new PolygonPointsService(ImmediateScheduler.Instance, ImmediateScheduler.Instance),
            ImmediateScheduler.Instance);

        model.Connect(Observable.Range(0, 500).Select(i => (PointChange)new PointChange.Add(P(i))).SubscribeOn(TaskPoolScheduler.Default));

        // Опрашиваем состояние, а не ждём событие: присваивание списка точек атомарно, а на опросе не теряется ни одно уведомление.
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (model.Points.Count < 500 && DateTime.UtcNow < deadline)
            await Task.Delay(10, TestContext.Current.CancellationToken);

        Assert.Equal(Enumerable.Range(0, 500).Select(i => P(i)), model.Points);
    }

    [Fact]
    public async Task Удаление_считаемой_точки_отбрасывает_результат_на_настоящих_потоках()
    {
        using var model = new CrossPlotModel(new PolygonPointsService(ImmediateScheduler.Instance, ImmediateScheduler.Instance),
            ImmediateScheduler.Instance);
        model.Points = [P(1), P(2)];

        var stepStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishStep = new TaskCompletionSource<PlotPoint>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pointRemoved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var keyRejected = new TaskCompletionSource<PointChangeRejected>(TaskCreationOptions.RunContinuationsAsynchronously);

        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CrossPlotModel.Points) && model.Points.Count == 1)
                pointRemoved.TrySetResult(true);
        };
        using var rejected = model.Rejected.Subscribe(r =>
        {
            if (r.Kind == PointChangeRejectedKind.KeyMissing)
                keyRejected.TrySetResult(r);
        });

        var recalc = new RecalcService().Recalculate(() => model.Snapshot, async (point, token) =>
        {
            stepStarted.TrySetResult(true);
            return await finishStep.Task.WaitAsync(token);
        }, TimeSpan.FromSeconds(30)); // второй шаг не начнётся, пока проверяем устаревший результат
        using var recalcConnection = model.Connect(recalc.SelectMany(MainViewModel.ToChanges));
        await stepStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        var removal = new Subject<PointChange>();
        using var removeConnection = model.Connect(removal);
        removal.OnNext(new PointChange.RemoveKey(0));
        await pointRemoved.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        finishStep.SetResult(P(101)); // результат для ключа 0 уже устарел
        var rejectedChange = await keyRejected.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Contains("нет точки с ключом 0", rejectedChange.Reason);
        Assert.Equal([P(2)], model.Points); // чужая точка не получила результат удалённой
    }

    [Fact]
    public void После_отключения_неприменённые_изменения_отбрасываются()
    {
        using var s = new Setup();
        var source = new Subject<PointChange>();
        var connection = s.Model.Connect(source);
        source.OnNext(new PointChange.Add(P(1)));

        connection.Dispose();
        s.NextFrame();
        source.OnNext(new PointChange.Add(P(2)));
        s.NextFrame();

        Assert.Empty(s.Model.Points);
    }

    [Fact]
    public void Подключения_живут_одновременно_отключение_одного_не_трогает_другие()
    {
        using var s = new Setup();
        var first = new Subject<PointChange>();
        var second = new Subject<PointChange>();
        var firstConnection = s.Model.Connect(first);
        s.Model.Connect(second);

        first.OnNext(new PointChange.Add(P(1)));
        second.OnNext(new PointChange.Add(P(2)));
        s.NextFrame();
        Assert.Equal([P(1), P(2)], s.Model.Points); // ТЗ v3: несколько источников сразу

        firstConnection.Dispose();
        first.OnNext(new PointChange.Add(P(3)));  // отключённый источник больше не слышен
        second.OnNext(new PointChange.Add(P(4))); // а второй работает дальше
        s.NextFrame();

        Assert.Equal([P(1), P(2), P(4)], s.Model.Points);
        Assert.Equal([0L, 1, 2], s.Model.PointKeys);
    }

    [Fact]
    public void Пачка_уже_стоящая_в_очереди_UI_не_применяется_после_отключения()
    {
        var ui = new TestScheduler();
        using var s = new Setup(ui);
        var source = new Subject<PointChange>();
        s.Model.Connect(source);
        source.OnNext(new PointChange.Add(P(1)));
        s.NextFrame(); // пачка собрана и ждёт UI-поток

        s.Model.Disconnect();
        ui.AdvanceBy(1);

        Assert.Empty(s.Model.Points);
    }

    [Fact]
    public void Новый_набор_внутри_пачки_отменяет_прежние_изменения_и_показывает_скрытые()
    {
        using var s = new Setup();
        s.Model.Points = [P(1), P(2)];
        var source = new Subject<PointChange>();
        s.Model.Connect(source);

        source.OnNext(new PointChange.Hide(0));
        source.OnNext(new PointChange.Update(1, P(20)));
        source.OnNext(new PointChange.Replace([P(7), P(8), P(9)]));
        s.NextFrame();

        Assert.Equal([P(7), P(8), P(9)], s.Model.Points);
        Assert.Empty(s.Model.HiddenPoints);
    }

    [Fact]
    public void Ошибочные_изменения_отклоняются_с_причиной_остальные_применяются()
    {
        using var s = new Setup();
        s.Model.Points = [P(1), P(2)];
        var source = new Subject<PointChange>();
        s.Model.Connect(source);

        source.OnNext(new PointChange.Update(5, P(3)));              // номера нет
        source.OnNext(new PointChange.Add(new PlotPoint(1, 1, 150))); // C вне 0…100
        source.OnNext(new PointChange.Add(new PlotPoint(double.NaN, 1, 1)));
        source.OnNext(new PointChange.Remove(-1));
        source.OnNext(new PointChange.Add(P(3)));                     // верное
        s.NextFrame();

        Assert.Equal([P(1), P(2), P(3)], s.Model.Points);
        Assert.Collection(s.Rejected,
            r => Assert.Contains("нет точки с номером 5", r.Reason),
            r => Assert.Contains("C должно быть от 0 до 100", r.Reason),
            r => Assert.Contains("числами", r.Reason),
            r => Assert.Contains("нет точки с номером -1", r.Reason));
    }

    [Fact]
    public void Скрытие_и_показ_удаление_сдвигает_номера_скрытых()
    {
        using var s = new Setup();
        s.Model.Points = [P(0), P(1), P(2), P(3)];
        var source = new Subject<PointChange>();
        s.Model.Connect(source);

        source.OnNext(new PointChange.Hide(1));
        source.OnNext(new PointChange.Hide(3));
        s.NextFrame();
        Assert.Equal([1, 3], s.Model.HiddenPoints.Order());

        source.OnNext(new PointChange.Remove(0));
        source.OnNext(new PointChange.Show(0)); // бывшая точка 1 стала точкой 0
        s.NextFrame();

        Assert.Equal([P(1), P(2), P(3)], s.Model.Points);
        Assert.Equal([2], s.Model.HiddenPoints);
    }

    [Fact]
    public void Ошибка_потока_уходит_в_Rejected_применённое_остаётся()
    {
        using var s = new Setup();
        var source = new Subject<PointChange>();
        s.Model.Connect(source);
        source.OnNext(new PointChange.Add(P(1)));
        s.NextFrame();

        source.OnError(new InvalidOperationException("прибор отключился"));
        s.NextFrame();

        Assert.Equal([P(1)], s.Model.Points);
        var rejected = Assert.Single(s.Rejected);
        Assert.Null(rejected.Change);
        Assert.Contains("прибор отключился", rejected.Reason);
    }
}
