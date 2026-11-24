using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using CrossPlot.Chart;

namespace CrossPlot.Services;

/// <summary>
/// Набор приложения. Работы пишут в Points непосредственно под EnterReadLock,
/// а Publish получает исключительный доступ только на время создания кадра.
/// Скрипт и асинхронные ожидания выполняются вне этих секций.
/// </summary>
public sealed class PointDataSet : IDisposable
{
    private readonly CrossPlotModel _chart;
    private readonly long _generation;
    private long _nextKey;
    private int _reservedCount;

    /// <summary>Создаёт и подключает новый набор из UI-потока.</summary>
    public PointDataSet(CrossPlotModel chart, IReadOnlyList<PlotPoint>? initial = null)
    {
        _chart = chart;
        if (initial is not null)
        {
            if (initial.Count > CrossPlotModel.MaxPoints)
                throw new ArgumentException("Больше 30 000 точек.", nameof(initial));
            for (var index = 0; index < initial.Count; index++)
                Points[index] = initial[index].Normalize();
            _nextKey = initial.Count;
            _reservedCount = initial.Count;
        }
        chart.Source = Points;
        _generation = chart.SourceGeneration;
    }

    /// <summary>Общий конкурентный словарь, в который пишут фоновые работы.</summary>
    public ConcurrentDictionary<long, PlotPoint> Points { get; } = new();

    /// <summary>Ключ точки и номер запуска, который её скрыл.</summary>
    public ConcurrentDictionary<long, long> HiddenKeys { get; } = new();

    /// <summary>
    /// Разделяемая секция предназначена для синхронной записи целого пакета.
    /// Исключительную секцию получает Publish для копирования согласованного кадра.
    /// </summary>
    public ReaderWriterLockSlim PublicationGate { get; } = new(LockRecursionPolicy.NoRecursion);

    /// <summary>Выдаёт новый ключ, который не переиспользуется в пределах набора.</summary>
    public long NextKey() => Interlocked.Increment(ref _nextKey) - 1;

    /// <summary>Резервирует место до прямой вставки в словарь.</summary>
    public bool ReservePoint()
    {
        var count = Volatile.Read(ref _reservedCount);
        while (count < CrossPlotModel.MaxPoints)
        {
            var actual = Interlocked.CompareExchange(ref _reservedCount, count + 1, count);
            if (actual == count)
                return true;
            count = actual;
        }
        return false;
    }

    /// <summary>Освобождает место после успешного удаления или неуспешной вставки.</summary>
    public void ReleasePoint() => Interlocked.Decrement(ref _reservedCount);

    /// <summary>
    /// Создаёт кадр после завершения активных записей. Вызывать после выхода из секции записи.
    /// Одновременно завершённые пакеты могут попасть в один кадр.
    /// </summary>
    public void Publish()
    {
        PublicationGate.EnterWriteLock();
        try
        {
            _chart.NotifyChanged(_generation, HiddenKeys.Keys);
        }
        finally
        {
            PublicationGate.ExitWriteLock();
        }
    }

    /// <summary>Освобождает синхронизацию после завершения всех работ этого набора.</summary>
    public void Dispose() => PublicationGate.Dispose();
}
