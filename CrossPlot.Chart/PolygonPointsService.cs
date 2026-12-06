using System;
using System.Collections.Generic;
using System.Reactive.Concurrency;
using System.Reactive.Linq;

namespace CrossPlot.Chart;

/// <summary>Строка панели. Номер — позиция точки в полном наборе, начиная с единицы.</summary>
public sealed record PointRef(long Number, double X, double Y, double C, string Polygon);

/// <summary>
/// Список точек для правой панели (T11, US-4, сценарии 1, 3, 4). Это Rx-сервис: модель представления только подписывается.
/// Есть полигоны — в списке точки внутри них и на границе; полигонов нет — все точки.
/// </summary>
public interface IPolygonPointsService
{
    /// <summary>
    /// Список точек, который пересчитывается при каждом изменении точек или полигонов.
    /// Точки приходят копиями списка в порядке коллекции.
    /// </summary>
    IObservable<IReadOnlyList<PointRef>> PointsInPolygons(
        IObservable<IReadOnlyList<PlotPoint>> points,
        IObservable<IReadOnlyList<PlotPolygon>> polygons);
}

/// <summary>
/// Конвейер: CombineLatest(точки, полигоны) → Throttle 50 мс → расчёт в фоне → Switch.
/// Throttle склеивает частые изменения (добавление и удаление точек, смена контуров) в один расчёт.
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
        IObservable<IReadOnlyList<PlotPoint>> points,
        IObservable<IReadOnlyList<PlotPolygon>> polygons) =>
        // Switch вызываем явно из Rx.NET: у ReactiveUI.Binding есть одноимённое расширение, и короткая запись неоднозначна.
        Observable.Switch(points.CombineLatest(polygons, (p, g) => (Points: p, Polygons: g))
            .Throttle(Quiet, _throttle)
            .Select(input => Observable.Start(() => Compute(input.Points, input.Polygons), _background)));

    /// <summary>Формирует по одной строке на точку, перечисляя все содержащие её полигоны.</summary>
    public static IReadOnlyList<PointRef> Compute(IReadOnlyList<PlotPoint> points, IReadOnlyList<PlotPolygon> polygons)
    {
        var rows = new List<PointRef>();
        if (polygons.Count == 0)
        {
            for (var i = 0; i < points.Count; i++)
                rows.Add(Row(points, i, ""));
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
                rows.Add(Row(points, index, string.Join(", ", matches)));
        return rows;
    }

    /// <summary>Собирает строку панели из точки и позиции; готовый список имён полигонов передаётся вызывающим кодом.</summary>
    private static PointRef Row(IReadOnlyList<PlotPoint> points, int index, string polygon)
    {
        var p = points[index];
        return new PointRef(index + 1, p.X, p.Y, p.C, polygon);
    }
}
