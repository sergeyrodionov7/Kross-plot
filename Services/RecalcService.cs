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

    /// <summary>Добавлена новая точка («Пересоздать»).</summary>
    Added,
}

/// <summary>Событие пересчёта: что произошло, с какой точкой (номер в списке, с 0) и её значения.</summary>
public sealed record PointUpdate(PointUpdateKind Kind, int Index, PlotPoint Point);

/// <summary>Шаг пересчёта не удался на точке номер <see cref="Index"/> (с 0).</summary>
public sealed class RecalcStepException(int index, Exception inner)
    : Exception($"Точка №{index + 1}: {inner.Message}", inner)
{
    public int Index { get; } = index;
}

/// <summary>
/// Пересчёт и пересоздание точек по таймеру (T13, T14, US-5). Rx-сервис: модель представления только подписывается.
/// Остановить — отписаться: идущий шаг скрипта отменяется, следующего не будет.
/// </summary>
public interface IRecalcService
{
    /// <summary>
    /// «Пересчитать»: точки по очереди, по кругу — 1, 2 … N, снова 1 …, пока не отпишутся.
    /// Для каждой: Started → шаг <paramref name="step"/> → Finished; между концом одной точки и началом следующей — <paramref name="interval"/>.
    /// Ошибка шага завершает поток с <see cref="RecalcStepException"/>.
    /// </summary>
    IObservable<PointUpdate> Recalculate(IReadOnlyList<PlotPoint> points,
        Func<PlotPoint, CancellationToken, Task<PlotPoint>> step, TimeSpan interval);

    /// <summary>
    /// «Пересоздать»: <paramref name="count"/> случайных точек в заданных диапазонах X и Y, C — от 0 до 100.
    /// Первая — сразу, каждая следующая — через <paramref name="interval"/>.
    /// </summary>
    IObservable<PointUpdate> Recreate(int count, AxisRange x, AxisRange y, TimeSpan interval, int? seed = null);
}

/// <summary>
/// Реализация на Rx.NET. Время идёт через <see cref="IScheduler"/>: в тестах — виртуальное (TestScheduler),
/// поэтому интервал в 500 мс проверяется без настоящего ожидания.
/// </summary>
public sealed class RecalcService(IScheduler? scheduler = null) : IRecalcService
{
    private readonly IScheduler _scheduler = scheduler ?? DefaultScheduler.Instance;

    public IObservable<PointUpdate> Recalculate(IReadOnlyList<PlotPoint> points,
        Func<PlotPoint, CancellationToken, Task<PlotPoint>> step, TimeSpan interval) =>
        Observable.Defer(() =>
        {
            if (points.Count == 0)
                return Observable.Empty<PointUpdate>();

            // Своя рабочая копия: каждый следующий проход считает уже пересчитанные значения.
            var work = points.ToArray();
            var next = -1;
            return Observable.Defer(() => StepAt(work, next = (next + 1) % work.Length, step, interval)).Repeat();
        });

    /// <summary>Одна точка: Started, шаг скрипта, Finished, затем пауза-интервал.</summary>
    private IObservable<PointUpdate> StepAt(PlotPoint[] work, int index,
        Func<PlotPoint, CancellationToken, Task<PlotPoint>> step, TimeSpan interval)
    {
        var started = Observable.Return(new PointUpdate(PointUpdateKind.Started, index, work[index]));
        var finished = Observable.FromAsync(ct => step(work[index], ct))
            .Catch<PlotPoint, Exception>(ex => ex is OperationCanceledException
                ? Observable.Empty<PlotPoint>() // отписались посреди шага — это остановка, а не ошибка
                : Observable.Throw<PlotPoint>(new RecalcStepException(index, ex)))
            .Do(p => work[index] = p)
            .Select(p => new PointUpdate(PointUpdateKind.Finished, index, p));
        var pause = Observable.Timer(interval, _scheduler).IgnoreElements().Select(_ => (PointUpdate)null!);
        return started.Concat(finished).Concat(pause);
    }

    public IObservable<PointUpdate> Recreate(int count, AxisRange x, AxisRange y, TimeSpan interval, int? seed = null) =>
        Observable.Defer(() =>
        {
            var random = seed is { } s ? new Random(s) : new Random();
            return Observable.Generate(
                0,
                i => i < count,
                i => i + 1,
                i => new PointUpdate(PointUpdateKind.Added, i, new PlotPoint(
                    x.Min + random.NextDouble() * (x.Max - x.Min),
                    y.Min + random.NextDouble() * (y.Max - y.Min),
                    Math.Round(random.NextDouble() * 100, 1))),
                i => i == 0 ? TimeSpan.Zero : interval,
                _scheduler);
        });
}
