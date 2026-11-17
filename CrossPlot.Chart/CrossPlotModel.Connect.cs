using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;

namespace CrossPlot.Chart;

/// <summary>
/// Асинхронный вход точек (T19, US-7; в v3 — T27, US-9: несколько источников сразу).
/// Источники подают изменения с любых потоков; модель сливает их в одну очередь, склеивает в пачки раз в кадр,
/// переносит в UI-поток и применяет пачку одной копией массива — так тысячи изменений в секунду не заваливают график.
/// Пишет в набор точек только UI-поток («один писатель»), поэтому источникам не нужны блокировки.
/// </summary>
public sealed partial class CrossPlotModel
{
    /// <summary>Длина кадра: изменения, пришедшие за это время, применяются одной пачкой.</summary>
    public static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(16);

    /// <summary>
    /// Одно событие из очереди: от какого подключения, само изменение или ошибка потока.
    /// Ни изменения, ни ошибки — источник завершился: подключение закроется, когда до этой отметки дойдёт очередь.
    /// </summary>
    private sealed record Incoming(int Connection, PointChange? Change, Exception? Error);

    private readonly IScheduler _frameScheduler;
    private readonly Subject<PointChangeRejected> _rejected = new();

    /// <summary>Общая очередь изменений всех подключений. Synchronize — потому что пишут в неё из разных потоков сразу.</summary>
    private readonly ISubject<Incoming> _incoming = Subject.Synchronize(new Subject<Incoming>());

    /// <summary>Живые подключения: номер → подписка на источник. Меняется и читается только в UI-потоке.</summary>
    private readonly Dictionary<int, IDisposable> _connections = [];

    private IDisposable? _incomingSubscription;
    private int _lastConnection;

    /// <summary>Отклонённые изменения с причиной (в UI-потоке). Никто не подписан — отказ просто пропускается.</summary>
    public IObservable<PointChangeRejected> Rejected => _rejected.AsObservable();

    /// <summary>
    /// Подключить источник изменений точек. Подключений может быть сколько угодно одновременно (ТЗ v3):
    /// их изменения сливаются в одну пачку кадра, порядок внутри каждого источника сохраняется.
    /// Изменения можно подавать с любого потока; применяются они в UI-потоке не чаще раза в кадр.
    /// Неверное изменение (номер или ключ не найден, C вне 0…100, не число, сверх <see cref="MaxPoints"/>)
    /// отклоняется и уходит в <see cref="Rejected"/>, остальные применяются.
    /// Ошибка самого потока тоже уходит в <see cref="Rejected"/> и закрывает только это подключение.
    /// Вызывать из UI-потока.
    /// </summary>
    /// <returns>Отключение этого источника: его изменения, ещё не применённые к этому моменту, отбрасываются; другие источники не трогаются.</returns>
    public IDisposable Connect(IObservable<PointChange> changes)
    {
        _incomingSubscription ??= _incoming
            .Buffer(Frame, _frameScheduler)
            .Where(batch => batch.Count > 0)
            .ObserveOn(UiScheduler)
            .Subscribe(Apply);

        var id = ++_lastConnection;
        var subscription = new SingleAssignmentDisposable();
        _connections[id] = subscription;
        subscription.Disposable = changes.Subscribe(
            change => _incoming.OnNext(new Incoming(id, change, null)),
            error => _incoming.OnNext(new Incoming(id, null, error)),
            // Источник закончился сам: всё, что он успел прислать, ещё применится, потом подключение закроется.
            () => _incoming.OnNext(new Incoming(id, null, null)));
        return Disposable.Create(() => Close(id));
    }

    /// <summary>Отключить все источники; их неприменённые изменения отбрасываются.</summary>
    public void Disconnect()
    {
        foreach (var subscription in _connections.Values)
            subscription.Dispose();
        _connections.Clear();
    }

    /// <summary>Закрывает одно подключение. Повторный вызов ничего не делает.</summary>
    private void Close(int id)
    {
        if (_connections.Remove(id, out var subscription))
            subscription.Dispose();
    }

    /// <summary>
    /// Применяет пачку: одна копия точек, ключей и скрытых точек на всю пачку, одно уведомление на свойство.
    /// Изменения уже закрытых подключений пропускаются.
    /// </summary>
    private void Apply(IList<Incoming> batch)
    {
        List<PlotPoint>? points = null;
        List<long>? keys = null;
        HashSet<int>? hidden = null;
        List<PlotPoint> Points_() => points ??= new List<PlotPoint>(Points);
        List<long> Keys_() => keys ??= new List<long>(PointKeys);
        HashSet<int> Hidden_() => hidden ??= new HashSet<int>(HiddenPoints);
        int Count() => points?.Count ?? Points.Count;
        // Ключи идут по возрастанию — номер точки по ключу ищется двоичным поиском.
        int IndexOfKey(long key) => keys is { } k ? Math.Max(-1, k.BinarySearch(key)) : Snapshot.IndexOf(key);

        void RemoveAt(int index)
        {
            Points_().RemoveAt(index);
            Keys_().RemoveAt(index);
            // Номера скрытых точек после удалённой сдвигаются вместе с точками.
            hidden = Hidden_().Where(i => i != index).Select(i => i > index ? i - 1 : i).ToHashSet();
        }

        foreach (var item in batch)
        {
            if (!_connections.ContainsKey(item.Connection))
                continue; // источник уже отключили — его запоздалые изменения не применяются

            if (item.Error is { } error)
            {
                _rejected.OnNext(new PointChangeRejected(null, $"Поток изменений оборвался: {error.Message}",
                    PointChangeRejectedKind.StreamFailed));
                Close(item.Connection);
                continue;
            }

            if (item.Change is not { } change)
            {
                Close(item.Connection); // отметка «источник завершился»: всё до неё уже применено
                continue;
            }

            var index = change switch
            {
                PointChange.UpdateKey u => IndexOfKey(u.Key),
                PointChange.RemoveKey r => IndexOfKey(r.Key),
                PointChange.HideKey h => IndexOfKey(h.Key),
                PointChange.ShowKey s => IndexOfKey(s.Key),
                _ => 0,
            };
            var (reason, kind) = Problem(change, index, Count());
            if (reason is not null)
            {
                _rejected.OnNext(new PointChangeRejected(change, reason, kind));
                continue;
            }

            switch (change)
            {
                case PointChange.Replace r:
                    points = new List<PlotPoint>(r.Points);
                    keys = Enumerable.Range(0, r.Points.Count).Select(i => (long)i).ToList();
                    _nextKey = r.Points.Count;
                    hidden = []; // у нового набора свои номера и ключи
                    break;
                case PointChange.Add a:
                    Points_().Add(a.Point);
                    Keys_().Add(_nextKey++);
                    break;
                case PointChange.Update u:
                    Points_()[u.Index] = u.Point;
                    break;
                case PointChange.Remove rm:
                    RemoveAt(rm.Index);
                    break;
                case PointChange.Hide h:
                    Hidden_().Add(h.Index);
                    break;
                case PointChange.Show s:
                    Hidden_().Remove(s.Index);
                    break;
                case PointChange.UpdateKey u:
                    Points_()[index] = u.Point;
                    break;
                case PointChange.RemoveKey:
                    RemoveAt(index);
                    break;
                case PointChange.HideKey:
                    Hidden_().Add(index);
                    break;
                case PointChange.ShowKey:
                    Hidden_().Remove(index);
                    break;
            }
        }

        if (points is not null)
            SetPoints(points.ToArray(), (keys ?? (IReadOnlyList<long>)PointKeys).ToArray());
        if (hidden is not null && !hidden.SetEquals(HiddenPoints))
            HiddenPoints = hidden;
    }

    /// <summary>
    /// Можно ли применить изменение: (null, _) — можно, иначе причина отказа и его вид.
    /// <paramref name="index"/> — номер точки для изменений по ключу (−1 — ключа нет), <paramref name="count"/> — сколько точек сейчас.
    /// </summary>
    private static (string? Reason, PointChangeRejectedKind Kind) Problem(PointChange change, int index, int count)
    {
        (string?, PointChangeRejectedKind) Invalid(string? reason) => (reason, PointChangeRejectedKind.Invalid);
        (string?, PointChangeRejectedKind) Range(int i) => (CheckIndex(i, count), PointChangeRejectedKind.OutOfRange);
        (string?, PointChangeRejectedKind) Missing(long key) =>
            (index >= 0 ? null : $"нет точки с ключом {key}: точку №{key + 1} уже удалили", PointChangeRejectedKind.KeyMissing);

        return change switch
        {
            PointChange.Replace r => Invalid(r.Points
                .Select((p, i) => Check(p) is { } bad ? $"точка №{i + 1}: {bad}" : null)
                .FirstOrDefault(m => m is not null)),
            PointChange.Add a when Check(a.Point) is { } bad => Invalid(bad),
            PointChange.Add when count >= MaxPoints => ($"больше {MaxPoints} точек нельзя", PointChangeRejectedKind.Limit),
            PointChange.Add => default,
            PointChange.Update u when CheckIndex(u.Index, count) is not null => Range(u.Index),
            PointChange.Update u => Invalid(Check(u.Point)),
            PointChange.Remove rm => Range(rm.Index),
            PointChange.Hide h => Range(h.Index),
            PointChange.Show s => Range(s.Index),
            PointChange.UpdateKey u when index < 0 => Missing(u.Key),
            PointChange.UpdateKey u => Invalid(Check(u.Point)),
            PointChange.RemoveKey r => Missing(r.Key),
            PointChange.HideKey h => Missing(h.Key),
            PointChange.ShowKey s => Missing(s.Key),
            _ => Invalid("неизвестный вид изменения"),
        };
    }

    /// <summary>Проверка номера точки: null — номер есть в наборе, иначе текст причины отказа.</summary>
    private static string? CheckIndex(int index, int count) =>
        index >= 0 && index < count ? null : $"нет точки с номером {index} (номера от 0 до {count - 1})";

    /// <summary>Проверка новой точки: X, Y и C — конечные числа, C от 0 до 100. null — точка подходит, иначе текст причины.</summary>
    private static string? Check(PlotPoint p)
    {
        if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(p.C))
            return "X, Y и C должны быть числами";
        if (p.C is < 0 or > 100)
            return $"C должно быть от 0 до 100, а указано {p.C}";
        return null;
    }
}
