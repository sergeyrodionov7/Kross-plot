using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using System.Threading;
using System.Threading.Tasks;
using CrossPlot.Chart;

namespace CrossPlot.Services;

/// <summary>Число пакетов, максимум точек в пакете и задержка между пакетами.</summary>
public sealed record BatchSettings(int Count, int Size, TimeSpan Delay)
{
    /// <summary>Отклоняет N и M вне 1–30 000 и задержку вне 0–1 часа до начала работы с набором.</summary>
    public void Validate()
    {
        if (Count is < 1 or > 30_000 || Size is < 1 or > 30_000 || Delay < TimeSpan.Zero || Delay > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(Count), "N и M — от 1 до 30 000, задержка — от 0 до 3 600 000 мс.");
    }
}

/// <summary>Итог уже применённого пакета.</summary>
public sealed record BatchProgress(int Number, int Applied, int Skipped);

/// <summary>Причина завершения работы и число применённых пакетов.</summary>
public sealed record JobResult(int Batches, string Reason);

/// <summary>
/// Работы напрямую меняют ConcurrentDictionary приложения. Чтение другой работой
/// может видеть середину пакета. Публикация согласуется через PointDataSet.
/// </summary>
public sealed class RecalcService(IScheduler? scheduler = null)
{
    private readonly IScheduler _scheduler = scheduler ?? DefaultScheduler.Instance;

    /// <summary>Добавляет случайные точки целыми пакетами с атомарным резервом ёмкости. Первый пакет выполняется сразу, задержка есть только между пакетами.</summary>
    public async Task<JobResult> AddAsync(PointDataSet data, BatchSettings settings, AxisRange x, AxisRange y,
        Action<BatchProgress> progress, CancellationToken token, int? seed = null)
    {
        settings.Validate();
        var random = seed is { } value ? new Random(value) : new Random();
        for (var batch = 1; batch <= settings.Count; batch++)
        {
            token.ThrowIfCancellationRequested();
            var points = new PlotPoint[settings.Size];
            for (var index = 0; index < points.Length; index++)
            {
                var tx = random.NextDouble();
                var ty = random.NextDouble();
                points[index] = new PlotPoint(x.Min * (1 - tx) + x.Max * tx,
                    y.Min * (1 - ty) + y.Max * ty, random.NextDouble() * 100);
            }
            var applied = 0;
            data.PublicationGate.EnterReadLock();
            try
            {
                token.ThrowIfCancellationRequested();
                foreach (var point in points)
                {
                    if (!data.ReservePoint())
                        break;
                    if (data.Points.TryAdd(data.NextKey(), point))
                        applied++;
                    else
                        data.ReleasePoint();
                }
            }
            finally { data.PublicationGate.ExitReadLock(); }
            data.Publish();
            progress(new BatchProgress(batch, applied, 0));
            if (applied < settings.Size)
                return new JobResult(batch, "достигнут предел 30 000 точек");
            if (batch < settings.Count)
                await Pause(settings.Delay, token).ConfigureAwait(false);
        }
        return new JobResult(settings.Count, "готово");
    }

    /// <summary>Удаляет случайные ключи без повторов за запуск и освобождает их ёмкость; публикует целый пакет и завершает обход на неполном остатке.</summary>
    public async Task<JobResult> RemoveAsync(PointDataSet data, BatchSettings settings,
        Action<BatchProgress> progress, CancellationToken token, int? seed = null)
    {
        settings.Validate();
        var random = seed is { } value ? new Random(value) : new Random();
        var selected = new HashSet<long>();
        for (var batch = 1; batch <= settings.Count; batch++)
        {
            token.ThrowIfCancellationRequested();
            var keys = Choose(data, selected, settings.Size, random);
            if (keys.Length == 0)
                return new JobResult(batch - 1, "точек не осталось");
            var applied = 0;
            data.PublicationGate.EnterReadLock();
            try
            {
                token.ThrowIfCancellationRequested();
                foreach (var key in keys)
                {
                    if (data.Points.TryRemove(key, out _))
                    {
                        data.ReleasePoint();
                        data.HiddenKeys.TryRemove(key, out _);
                        applied++;
                    }
                }
            }
            finally { data.PublicationGate.ExitReadLock(); }
            data.Publish();
            progress(new BatchProgress(batch, applied, keys.Length - applied));
            if (keys.Length < settings.Size || !data.Points.Keys.Any(key => !selected.Contains(key)))
                return new JobResult(batch, "точек не осталось");
            if (batch < settings.Count)
                await Pause(settings.Delay, token).ConfigureAwait(false);
        }
        return new JobResult(settings.Count, "готово");
    }

    /// <summary>Скрывает выбранный пакет и готовит все результаты вне блокировки. Записывает только сохранившиеся ключи; при ошибке или отмене возвращает видимость без частичной записи результатов.</summary>
    public async Task<JobResult> RecalculateAsync(PointDataSet data, long runId, BatchSettings settings,
        Func<PlotPoint, CancellationToken, Task<PlotPoint>> step, Action<BatchProgress> progress,
        CancellationToken token, int? seed = null)
    {
        settings.Validate();
        var random = seed is { } value ? new Random(value) : new Random();
        var selected = new HashSet<long>();
        try
        {
            for (var batch = 1; batch <= settings.Count; batch++)
            {
                token.ThrowIfCancellationRequested();
                var keys = Choose(data, selected, settings.Size, random);
                if (keys.Length == 0)
                    return new JobResult(batch - 1, "подходящих точек не осталось");
                var input = new List<KeyValuePair<long, PlotPoint>>();
                data.PublicationGate.EnterReadLock();
                try
                {
                    token.ThrowIfCancellationRequested();
                    foreach (var key in keys)
                        if (data.Points.TryGetValue(key, out var point))
                        {
                            data.HiddenKeys[key] = runId;
                            input.Add(new(key, point));
                        }
                }
                finally { data.PublicationGate.ExitReadLock(); }
                data.Publish();
                var results = new List<KeyValuePair<long, PlotPoint>>();
                foreach (var entry in input)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var point = await step(entry.Value, token).WaitAsync(token).ConfigureAwait(false);
                        results.Add(new(entry.Key, point.Normalize()));
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception error)
                    {
                        throw new InvalidOperationException($"Точка №{entry.Key + 1}: {error.Message}", error);
                    }
                }
                var applied = 0;
                data.PublicationGate.EnterReadLock();
                try
                {
                    token.ThrowIfCancellationRequested();
                    foreach (var result in results)
                    {
                        if (data.Points.TryGetValue(result.Key, out var current) &&
                            data.Points.TryUpdate(result.Key, result.Value, current))
                            applied++;
                        data.HiddenKeys.TryRemove(result.Key, out _);
                    }
                }
                finally { data.PublicationGate.ExitReadLock(); }
                data.Publish();
                progress(new BatchProgress(batch, applied, keys.Length - applied));
                if (keys.Length < settings.Size || !data.Points.Keys.Any(key => !selected.Contains(key)))
                    return new JobResult(batch, "подходящих точек не осталось");
                if (batch < settings.Count)
                    await Pause(settings.Delay, token).ConfigureAwait(false);
            }
            return new JobResult(settings.Count, "готово");
        }
        finally
        {
            var cleared = false;
            data.PublicationGate.EnterReadLock();
            try
            {
                foreach (var entry in data.HiddenKeys)
                    if (entry.Value == runId && data.HiddenKeys.TryRemove(entry.Key, out _))
                        cleared = true;
            }
            finally { data.PublicationGate.ExitReadLock(); }
            if (cleared)
                data.Publish();
        }
    }

    /// <summary>Выбирает до size случайных существующих ключей, ещё не выбранных этим запуском, и сразу помечает их использованными.</summary>
    private static long[] Choose(PointDataSet data, HashSet<long> selected, int size, Random random)
    {
        var candidates = data.Points.Keys.Where(key => !selected.Contains(key)).OrderBy(key => key).ToArray();
        random.Shuffle(candidates);
        var keys = candidates.Take(size).ToArray();
        selected.UnionWith(keys);
        return keys;
    }

    /// <summary>Ожидает межпакетную задержку на заданном планировщике; токен прерывает ожидание при остановке.</summary>
    private Task Pause(TimeSpan interval, CancellationToken token) =>
        Observable.Timer(interval, _scheduler).ToTask(token);
}
