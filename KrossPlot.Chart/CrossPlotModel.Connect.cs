using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;

namespace KrossPlot.Chart;

/// <summary>
/// Асинхронный вход точек (T19, US-7; контракт — этап 3 «Замысел и контракты»).
/// Источник подаёт изменения с любого потока; модель склеивает их в пачки раз в кадр, переносит в UI-поток
/// и применяет пачку одной копией массива — так тысячи изменений в секунду не заваливают график.
/// </summary>
public sealed partial class CrossPlotModel
{
    /// <summary>Длина кадра: изменения, пришедшие за это время, применяются одной пачкой.</summary>
    public static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(16);

    private readonly IScheduler _frameScheduler;
    private readonly SerialDisposable _connection = new();
    private readonly Subject<PointChangeRejected> _rejected = new();

    /// <summary>Номер подключения: пачка, пришедшая от уже отключённого источника, не применяется.</summary>
    private int _generation;

    /// <summary>Отклонённые изменения с причиной (в UI-потоке). Никто не подписан — отказ просто пропускается.</summary>
    public IObservable<PointChangeRejected> Rejected => _rejected.AsObservable();

    /// <summary>
    /// Подключить источник изменений точек. Источник один: новое подключение отключает прежнее.
    /// Изменения можно подавать с любого потока; применяются они в UI-потоке пачками не чаще раза в кадр,
    /// порядок сохраняется, ни одно не теряется. Неверное изменение (номер вне списка, C вне 0…100, не число)
    /// отклоняется и уходит в <see cref="Rejected"/>, остальные применяются.
    /// Ошибка самого потока тоже уходит в <see cref="Rejected"/> и закрывает подключение.
    /// Вызывать из UI-потока.
    /// </summary>
    /// <returns>Отключение: изменения, ещё не применённые к этому моменту, отбрасываются.</returns>
    public IDisposable Connect(IObservable<PointChange> changes)
    {
        var generation = ++_generation;
        _connection.Disposable = changes
            .Buffer(Frame, _frameScheduler)
            .Where(batch => batch.Count > 0)
            .ObserveOn(UiScheduler)
            .Subscribe(
                batch =>
                {
                    if (generation == _generation)
                        Apply(batch);
                },
                error =>
                {
                    if (generation == _generation)
                        _rejected.OnNext(new PointChangeRejected(null, $"Поток изменений оборвался: {error.Message}"));
                });
        return Disposable.Create(() =>
        {
            // Отключаем, только если это подключение ещё текущее: позднее подключение не трогаем.
            if (generation == _generation)
                Disconnect();
        });
    }

    /// <summary>Отключить текущий источник; его неприменённые изменения отбрасываются.</summary>
    public void Disconnect()
    {
        _generation++;
        _connection.Disposable = null;
    }

    /// <summary>Применяет пачку: одна копия точек и скрытых точек на всю пачку, одно уведомление на свойство.</summary>
    private void Apply(IList<PointChange> batch)
    {
        List<PlotPoint>? points = null;
        HashSet<int>? hidden = null;
        List<PlotPoint> Points_() => points ??= new List<PlotPoint>(Points);
        HashSet<int> Hidden_() => hidden ??= new HashSet<int>(HiddenPoints);
        int Count() => points?.Count ?? Points.Count;

        foreach (var change in batch)
        {
            var problem = change switch
            {
                PointChange.Replace r => r.Points.Select((p, i) => Check(p) is { } bad ? $"точка №{i + 1}: {bad}" : null)
                    .FirstOrDefault(m => m is not null),
                PointChange.Add a => Check(a.Point),
                PointChange.Update u => CheckIndex(u.Index, Count()) ?? Check(u.Point),
                PointChange.Remove rm => CheckIndex(rm.Index, Count()),
                PointChange.Hide h => CheckIndex(h.Index, Count()),
                PointChange.Show s => CheckIndex(s.Index, Count()),
                _ => "неизвестный вид изменения",
            };
            if (problem is not null)
            {
                _rejected.OnNext(new PointChangeRejected(change, problem));
                continue;
            }

            switch (change)
            {
                case PointChange.Replace r:
                    points = new List<PlotPoint>(r.Points);
                    hidden = []; // у нового набора свои номера
                    break;
                case PointChange.Add a:
                    Points_().Add(a.Point);
                    break;
                case PointChange.Update u:
                    Points_()[u.Index] = u.Point;
                    break;
                case PointChange.Remove rm:
                    Points_().RemoveAt(rm.Index);
                    // Номера скрытых точек после удалённой сдвигаются вместе с точками.
                    hidden = Hidden_().Where(i => i != rm.Index).Select(i => i > rm.Index ? i - 1 : i).ToHashSet();
                    break;
                case PointChange.Hide h:
                    Hidden_().Add(h.Index);
                    break;
                case PointChange.Show s:
                    Hidden_().Remove(s.Index);
                    break;
            }
        }

        if (points is not null)
            Points = points.ToArray();
        if (hidden is not null && !hidden.SetEquals(HiddenPoints))
            HiddenPoints = hidden;
    }

    private static string? CheckIndex(int index, int count) =>
        index >= 0 && index < count ? null : $"нет точки с номером {index} (номера от 0 до {count - 1})";

    private static string? Check(PlotPoint p)
    {
        if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(p.C))
            return "X, Y и C должны быть числами";
        if (p.C is < 0 or > 100)
            return $"C должно быть от 0 до 100, а указано {p.C}";
        return null;
    }
}
