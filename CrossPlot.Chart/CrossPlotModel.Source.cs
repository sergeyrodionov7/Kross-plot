using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Concurrency;
using System.Threading;
using ReactiveUI;

namespace CrossPlot.Chart;

public sealed partial class CrossPlotModel
{
    private readonly object _publicationGate = new();
    private ConcurrentDictionary<long, PlotPoint> _source = new();
    private long _sourceGeneration;
    private long _publicationVersion;
    private bool _sourceDisposed;
    private PlotFrame _frame = PlotFrame.Empty;

    /// <summary>
    /// Открытый словарь приложения. Заменяйте источник из UI-потока.
    /// После фоновой записи вызывайте <see cref="NotifyChanged"/>.
    /// </summary>
    public ConcurrentDictionary<long, PlotPoint> Source
    {
        get
        {
            lock (_publicationGate)
                return _source;
        }
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_publicationGate)
            {
                ObjectDisposedException.ThrowIf(_sourceDisposed, this);
                if (ReferenceEquals(value, _source))
                    return;
                _source = value;
                _sourceGeneration++;
            }
            this.RaisePropertyChanged(nameof(Source));
            this.RaisePropertyChanged(nameof(SourceGeneration));
            NotifyChanged(SourceGeneration);
        }
    }

    /// <summary>Поколение, которое работа запоминает вместе с источником до начала расчёта.</summary>
    public long SourceGeneration
    {
        get
        {
            lock (_publicationGate)
                return _sourceGeneration;
        }
    }

    /// <summary>Последний согласованный кадр для привязки контрола.</summary>
    public PlotFrame Frame
    {
        get => Volatile.Read(ref _frame);
        private set
        {
            this.RaisePropertyChanging(nameof(Frame));
            Volatile.Write(ref _frame, value);
            this.RaisePropertyChanged(nameof(Frame));
        }
    }

    /// <summary>
    /// Синхронно копирует источник и скрытые ключи, затем публикует готовый кадр в UI.
    /// Приложение исключает запись пакетов на время этого вызова своим протоколом публикации.
    /// Уведомление от старого поколения игнорируется.
    /// </summary>
    public void NotifyChanged(long generation, IEnumerable<long>? hiddenKeys = null)
    {
        PlotFrame frame;
        lock (_publicationGate)
        {
            if (_sourceDisposed || generation != _sourceGeneration)
                return;
            var entries = _source.ToArray();
            Array.Sort(entries, (left, right) => left.Key.CompareTo(right.Key));
            var snapshot = new PointsSnapshot(entries.Select(entry => entry.Key).ToArray(),
                entries.Select(entry => entry.Value.Normalize()).ToArray());
            frame = new PlotFrame(snapshot, hiddenKeys ?? [], generation, ++_publicationVersion);
        }

        UiScheduler.Schedule(() =>
        {
            lock (_publicationGate)
            {
                if (_sourceDisposed || frame.Generation != _sourceGeneration || frame.Version <= Frame.Version)
                    return;
            }
            Frame = frame;
            this.RaisePropertyChanged(nameof(Points));
        });
    }

    /// <summary>Запрещает новые и уже поставленные в UI-очередь публикации после освобождения модели.</summary>
    private void DisposeSource()
    {
        lock (_publicationGate)
            _sourceDisposed = true;
    }
}
