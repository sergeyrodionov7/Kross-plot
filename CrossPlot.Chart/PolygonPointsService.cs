using System;
using System.Collections.Generic;
using System.Reactive.Concurrency;
using System.Reactive.Linq;

namespace CrossPlot.Chart;

/// <summary>
/// Строка правой панели: номер точки, её X, Y, C и имена всех содержащих её полигонов через запятую.
/// Номер — постоянный ключ точки + 1 (ТЗ v3, В-33): после удалений в нумерации остаются дыры,
/// зато номер точки не меняется, пока она есть. Для только что загруженного файла номер совпадает со строкой файла.
/// </summary>
public sealed record PointRef(long Number, double X, double Y, double C, string Polygon);

/// <summary>
/// Список точек для правой панели (T11, US-4, сценарии 1, 3, 4). Это Rx-сервис: модель представления только подписывается.
/// Есть полигоны — в списке точки внутри них и на границе; полигонов нет — все точки.
/// </summary>
public interface IPolygonPointsService
{
    /// <summary>
    /// Список точек, который пересчитывается при каждом изменении точек или полигонов.
    /// Точки приходят снимками с ключами — номер строки панели берётся из ключа.
    /// </summary>
    IObservable<IReadOnlyList<PointRef>> PointsInPolygons(
        IObservable<PointsSnapshot> points,
        IObservable<IReadOnlyList<PlotPolygon>> polygons);
}

/// <summary>
/// Конвейер: CombineLatest(точки, полигоны) → Throttle 50 мс → расчёт в фоне → Switch.
/// Throttle склеивает частые изменения (пересчёт точек по таймеру, протяжка) в один расчёт.
/// Switch отбрасывает устаревший расчёт: если полигон удалили, пока считался список по нему,
/// до панели дойдёт только список без него — это закрывает гонку из разбора этапа 3.
/// </summary>
public sealed class PolygonPointsService(IScheduler? throttleScheduler = null, IScheduler? backgroundScheduler = null)
    : IPolygonPointsService
{
    /// <summary>Сколько ждать тишины перед расчётом.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(50);

    private readonly IScheduler _throttle = throttleScheduler ?? DefaultScheduler.Instance;
    private readonly IScheduler _background = backgroundScheduler ?? TaskPoolScheduler.Default;

    /// <summary>
    /// Список точек в полигонах как поток: при любом изменении точек или полигонов ждёт 50 мс тишины,
    /// считает в фоне, а устаревший расчёт отбрасывает (Switch).
    /// </summary>
    public IObservable<IReadOnlyList<PointRef>> PointsInPolygons(
        IObservable<PointsSnapshot> points,
        IObservable<IReadOnlyList<PlotPolygon>> polygons) =>
        // Switch вызываем явно из Rx.NET: у ReactiveUI.Binding есть одноимённое расширение, и короткая запись неоднозначна.
        Observable.Switch(points.CombineLatest(polygons, (p, g) => (Points: p, Polygons: g))
            .Throttle(Quiet, _throttle)
            .Select(input => Observable.Start(() => Compute(input.Points, input.Polygons), _background)));

    /// <summary>То же для списка точек без ключей: ключ точки = её номер (так было в v2).</summary>
    public IObservable<IReadOnlyList<PointRef>> PointsInPolygons(
        IObservable<IReadOnlyList<PlotPoint>> points,
        IObservable<IReadOnlyList<PlotPolygon>> polygons) =>
        PointsInPolygons(points.Select(PointsSnapshot.FromPoints), polygons);

    /// <summary>Расчёт для списка без ключей: номер строки = номер точки + 1.</summary>
    public static IReadOnlyList<PointRef> Compute(IReadOnlyList<PlotPoint> points, IReadOnlyList<PlotPolygon> polygons) =>
        Compute(PointsSnapshot.FromPoints(points), polygons);

    /// <summary>Возвращает по одной строке на ключ: все содержащие точку полигоны перечисляются в порядке создания, граница входит в полигон. Без полигонов возвращает все точки.</summary>
    public static IReadOnlyList<PointRef> Compute(PointsSnapshot snapshot, IReadOnlyList<PlotPolygon> polygons)
    {
        var points = snapshot.Points;
        var keys = snapshot.Keys;
        var rows = new List<PointRef>();
        if (polygons.Count == 0)
        {
            for (var i = 0; i < points.Count; i++)
                rows.Add(Row(points, keys, i, ""));
            return rows;
        }

        var names = new List<string>[points.Count];
        foreach (var polygon in polygons)
        {
            foreach (var index in PolygonGeometry.PointsInside(points, polygon.Vertices))
            {
                names[index] ??= [];
                names[index].Add(polygon.Name);
            }
        }
        for (var index = 0; index < points.Count; index++)
            if (names[index] is { } matches)
                rows.Add(Row(points, keys, index, string.Join(", ", matches)));
        return rows;
    }

    /// <summary>Собирает строку панели из точки и её ключа; готовый список имён полигонов передаётся вызывающим кодом.</summary>
    private static PointRef Row(IReadOnlyList<PlotPoint> points, IReadOnlyList<long> keys, int index, string polygon)
    {
        var p = points[index];
        return new PointRef(keys[index] + 1, p.X, p.Y, p.C, polygon);
    }
}
