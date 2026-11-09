using System.ComponentModel;
using System.Reactive.Concurrency;
using System.Reactive.Subjects;
using KrossPlot.Chart;
using Microsoft.Reactive.Testing;

namespace KrossPlot.Tests;

/// <summary>
/// Асинхронный вход точек (T19, US-7, сценарии 1–4) по таблице контракта этапа 3.
/// Кадр (16 мс) отсчитывают виртуальные часы TestScheduler — без настоящего ожидания.
/// </summary>
public class PointChangeTests
{
    private static readonly long FrameTicks = CrossPlotModel.Frame.Ticks;

    private sealed class Setup : IDisposable
    {
        public TestScheduler Time { get; } = new();
        public CrossPlotModel Model { get; }
        public List<PointChangeRejected> Rejected { get; } = [];
        public int PointsNotifications { get; private set; }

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

        public void NextFrame() => Time.AdvanceBy(FrameTicks);

        public void ResetNotifications() => PointsNotifications = 0;

        public void Dispose() => Model.Dispose();
    }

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
    public void Изменения_с_другого_потока_доходят_до_модели()
    {
        using var model = new CrossPlotModel(new PolygonPointsService(ImmediateScheduler.Instance, ImmediateScheduler.Instance),
            ImmediateScheduler.Instance);
        var done = new ManualResetEventSlim();
        using var _ = model.WhenPointsCount(500, done);

        model.Connect(Observable.Range(0, 500).Select(i => (PointChange)new PointChange.Add(P(i))).SubscribeOn(TaskPoolScheduler.Default));

        Assert.True(done.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal(Enumerable.Range(0, 500).Select(i => P(i)), model.Points);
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
    public void Новое_подключение_отключает_прежнее()
    {
        using var s = new Setup();
        var old = new Subject<PointChange>();
        var fresh = new Subject<PointChange>();
        var oldConnection = s.Model.Connect(old);
        old.OnNext(new PointChange.Add(P(1)));

        s.Model.Connect(fresh);
        oldConnection.Dispose(); // запоздалое отключение старого не трогает новое
        old.OnNext(new PointChange.Add(P(2)));
        fresh.OnNext(new PointChange.Add(P(3)));
        s.NextFrame();

        Assert.Equal([P(3)], s.Model.Points);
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

internal static class PointChangeTestExtensions
{
    /// <summary>Сигнал, когда точек станет <paramref name="count"/>.</summary>
    public static IDisposable WhenPointsCount(this CrossPlotModel model, int count, ManualResetEventSlim done)
    {
        void Handler(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(CrossPlotModel.Points) && model.Points.Count == count)
                done.Set();
        }
        model.PropertyChanged += Handler;
        return System.Reactive.Disposables.Disposable.Create(() => model.PropertyChanged -= Handler);
    }
}
