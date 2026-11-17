using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using KrossPlot.Chart;

namespace KrossPlot.Services;

/// <summary>Что произошло с точкой.</summary>
public enum PointUpdateKind
{
    /// <summary>Скрипт начал считать точку — на это время она скрывается с графика.</summary>
    Started,

    /// <summary>Скрипт досчитал точку — она снова видна с новыми значениями.</summary>
    Finished,

    /// <summary>Добавлена новая точка («Добавить»).</summary>
    Added,

    /// <summary>Скрипт упал на точке — она остаётся прежней (в Point — значения до шага), пересчёт идёт дальше.</summary>
    Failed,

    /// <summary>Удалена точка («Удалить»).</summary>
    Removed,

    /// <summary>
    /// Работа закончилась сама раньше заданного: точек не осталось или достигнут предел 30 000.
    /// Причина — в <see cref="PointUpdate.Error"/>; после этого события поток завершается.
    /// </summary>
    Stopped,
}

/// <summary>
/// Событие работы: что произошло, с какой точкой (постоянный ключ, ТЗ v3), её значения и текст —
/// ошибка для Failed или причина для Stopped. У Added ключа ещё нет (его выдаст модель графика) — там −1.
/// </summary>
public sealed record PointUpdate(PointUpdateKind Kind, long Key, PlotPoint Point, string? Error = null);

/// <summary>Шаг пересчёта не удался на точке с ключом <see cref="Key"/>.</summary>
public sealed class RecalcStepException(long key, Exception inner)
    : Exception($"Точка №{key + 1}: {inner.Message}", inner)
{
    /// <summary>Ключ точки, на которой пересчёт остановился.</summary>
    public long Key { get; } = key;
}

/// <summary>
/// Три работы над точками (T28, US-9): «Пересчитать», «Добавить», «Удалить». Rx-сервис: модель представления
/// только подписывается, остановить работу — отписаться. Работы ничего не меняют сами: они читают снимок
/// набора точек (<see cref="PointsSnapshot"/>) и выдают события, а события превращаются в изменения графика.
/// Так все три работы могут идти одновременно — набор меняет только модель графика (один писатель).
/// </summary>
public interface IRecalcService
{
    /// <summary>
    /// «Пересчитать»: точки по очереди ключей, по кругу, пока не отпишутся. Перед каждым шагом берётся свежий
    /// снимок <paramref name="snapshot"/>: добавленные точки попадают в круг, удалённые пропускаются.
    /// Для каждой точки: Started → шаг <paramref name="step"/> → Finished; затем пауза <paramref name="interval"/>.
    /// Ошибка шага — Failed: точка остаётся прежней, пересчёт идёт дальше.
    /// Зависание шага (<see cref="Scripting.ScriptTimeoutException"/>) завершает поток с <see cref="RecalcStepException"/>.
    /// Точек не осталось — событие Stopped и конец потока (решение этапа 3 трека ТЗ v3).
    /// </summary>
    IObservable<PointUpdate> Recalculate(Func<PointsSnapshot> snapshot,
        Func<PlotPoint, CancellationToken, Task<PlotPoint>> step, TimeSpan interval);

    /// <summary>
    /// «Добавить»: <paramref name="count"/> случайных точек в диапазонах X и Y, C — от 0 до 100.
    /// Первая — сразу, каждая следующая — через <paramref name="interval"/>.
    /// Набор дошёл до <see cref="CrossPlotModel.MaxPoints"/> — событие Stopped и конец потока.
    /// </summary>
    IObservable<PointUpdate> Add(int count, AxisRange x, AxisRange y, TimeSpan interval,
        Func<PointsSnapshot> snapshot, int? seed = null);

    /// <summary>
    /// «Удалить»: <paramref name="count"/> случайных точек, по одной: первая — сразу, следующие — через <paramref name="interval"/>.
    /// Точек не осталось — событие Stopped и конец потока.
    /// </summary>
    IObservable<PointUpdate> Remove(int count, TimeSpan interval, Func<PointsSnapshot> snapshot, int? seed = null);
}

/// <summary>
/// Реализация на Rx.NET. Время идёт через <see cref="IScheduler"/>: в тестах — виртуальное (TestScheduler),
/// поэтому задержки проверяются без настоящего ожидания.
/// </summary>
public sealed class RecalcService(IScheduler? scheduler = null) : IRecalcService
{
    private readonly IScheduler _scheduler = scheduler ?? DefaultScheduler.Instance;

    /// <inheritdoc cref="IRecalcService.Recalculate"/>
    public IObservable<PointUpdate> Recalculate(Func<PointsSnapshot> snapshot,
        Func<PlotPoint, CancellationToken, Task<PlotPoint>> step, TimeSpan interval) =>
        Observable.Defer(() =>
        {
            long? last = null;
            return Observable.Defer(() =>
                {
                    // Свежий снимок перед каждой точкой: так видны и добавленные, и удалённые другими работами точки.
                    var current = snapshot();
                    if (current.NextKeyAfter(last) is not { } key || !current.TryGet(key, out var point))
                        return Observable.Throw<PointUpdate>(new StopSignal("точек не осталось — пересчёт остановлен"));
                    last = key;
                    return StepAt(key, point, step, interval);
                })
                .Repeat()
                // Ошибка-сигнал обрывает бесконечный повтор; наружу она выходит обычным событием Stopped.
                .Catch<PointUpdate, StopSignal>(stop =>
                    Observable.Return(new PointUpdate(PointUpdateKind.Stopped, -1, default, stop.Message)));
        });

    /// <summary>
    /// Пересчёт без модели графика — по своей копии точек (как в v2): ключ точки = её номер,
    /// результат шага сразу записывается в копию. Удобно для тестов и простых случаев.
    /// </summary>
    public IObservable<PointUpdate> Recalculate(IReadOnlyList<PlotPoint> points,
        Func<PlotPoint, CancellationToken, Task<PlotPoint>> step, TimeSpan interval) =>
        Observable.Defer(() =>
        {
            var work = points.ToArray();
            var current = PointsSnapshot.FromPoints(work);
            return Recalculate(() => current, step, interval)
                .Do(u =>
                {
                    if (u.Kind == PointUpdateKind.Finished)
                    {
                        work[u.Key] = u.Point;
                        current = PointsSnapshot.FromPoints(work);
                    }
                });
        });

    /// <summary>Одна точка: Started, шаг скрипта, Finished (или Failed), затем пауза-интервал.</summary>
    private IObservable<PointUpdate> StepAt(long key, PlotPoint before,
        Func<PlotPoint, CancellationToken, Task<PlotPoint>> step, TimeSpan interval)
    {
        var started = Observable.Return(new PointUpdate(PointUpdateKind.Started, key, before));
        var finished = Observable.FromAsync(ct => step(before, ct))
            .Select(p => new PointUpdate(PointUpdateKind.Finished, key, p))
            .Catch<PointUpdate, Exception>(ex => ex switch
            {
                // Отписались посреди шага — это остановка, а не ошибка.
                OperationCanceledException => Observable.Empty<PointUpdate>(),
                Scripting.ScriptTimeoutException => Observable.Throw<PointUpdate>(new RecalcStepException(key, ex)),
                // Любая другая ошибка — только эта точка: остаётся прежней, идём дальше.
                _ => Observable.Return(new PointUpdate(PointUpdateKind.Failed, key, before, $"Точка №{key + 1}: {ex.Message}")),
            });
        var pause = Observable.Timer(interval, _scheduler).IgnoreElements().Select(_ => (PointUpdate)null!);
        return started.Concat(finished).Concat(pause);
    }

    /// <summary>Внутренний сигнал «работа закончилась сама»: обрывает повтор и превращается в событие Stopped.</summary>
    private sealed class StopSignal(string reason) : Exception(reason);

    /// <inheritdoc cref="IRecalcService.Add"/>
    public IObservable<PointUpdate> Add(int count, AxisRange x, AxisRange y, TimeSpan interval,
        Func<PointsSnapshot> snapshot, int? seed = null) =>
        Observable.Defer(() =>
        {
            var random = seed is { } s ? new Random(s) : new Random();
            // Снимок обновляется раз в кадр, а добавлять можно чаще: точки «в пути» (отправлены, но ещё
            // не в снимке) считаем сами, чтобы не перескочить предел (разбор гонок, этап 4).
            PointsSnapshot? seen = null;
            var inFlight = 0;
            return Ticks(count, interval).Select(_ =>
            {
                var current = snapshot();
                if (!ReferenceEquals(current, seen))
                {
                    seen = current;
                    inFlight = 0;
                }
                if (current.Count + inFlight >= CrossPlotModel.MaxPoints)
                    return new PointUpdate(PointUpdateKind.Stopped, -1, default,
                        $"достигнут предел {CrossPlotModel.MaxPoints} точек — добавление остановлено");
                inFlight++;
                return new PointUpdate(PointUpdateKind.Added, -1, new PlotPoint(
                    x.Min + random.NextDouble() * (x.Max - x.Min),
                    y.Min + random.NextDouble() * (y.Max - y.Min),
                    Math.Round(random.NextDouble() * 100, 1)));
            }).TakeUntilStopped();
        });

    /// <inheritdoc cref="IRecalcService.Remove"/>
    public IObservable<PointUpdate> Remove(int count, TimeSpan interval, Func<PointsSnapshot> snapshot, int? seed = null) =>
        Observable.Defer(() =>
        {
            var random = seed is { } s ? new Random(s) : new Random();
            // Снимок может отставать на кадр: уже отправленные на удаление ключи помним и второй раз не выбираем.
            var sent = new HashSet<long>();
            return Ticks(count, interval).Select(_ =>
            {
                var current = snapshot();
                var candidates = current.Keys.Where(k => !sent.Contains(k)).ToArray();
                if (candidates.Length == 0)
                    return new PointUpdate(PointUpdateKind.Stopped, -1, default, "точек не осталось — удаление остановлено");
                var key = candidates[random.Next(candidates.Length)];
                sent.Add(key);
                current.TryGet(key, out var point);
                return new PointUpdate(PointUpdateKind.Removed, key, point);
            }).TakeUntilStopped();
        });

    /// <summary><paramref name="count"/> тиков: первый — сразу, следующие — через <paramref name="interval"/>.</summary>
    private IObservable<int> Ticks(int count, TimeSpan interval) =>
        Observable.Generate(0, i => i < count, i => i + 1, i => i, i => i == 0 ? TimeSpan.Zero : interval, _scheduler);
}

/// <summary>Вспомогательные операторы для потоков событий работ.</summary>
internal static class PointUpdateStreams
{
    /// <summary>Пропускает события до первого Stopped включительно и завершает поток.</summary>
    public static IObservable<PointUpdate> TakeUntilStopped(this IObservable<PointUpdate> updates) =>
        Observable.Create<PointUpdate>(observer => updates.Subscribe(
            u =>
            {
                observer.OnNext(u);
                if (u.Kind == PointUpdateKind.Stopped)
                    observer.OnCompleted();
            },
            observer.OnError,
            observer.OnCompleted));
}
