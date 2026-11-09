using System;
using System.Collections.Generic;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using KrossPlot.Chart;

namespace KrossPlot.Services;

/// <summary>Строка правой панели: номер точки (с 1, как в файле), её X, Y, C и имя полигона, в котором она лежит.</summary>
public sealed record PointRef(int Number, double X, double Y, double C, string Polygon);

/// <summary>
/// Список точек для правой панели (T11, US-4, сценарии 1, 3, 4). Это Rx-сервис: модель представления только подписывается.
/// Есть полигоны — в списке точки внутри них и на границе; полигонов нет — все точки.
/// </summary>
public interface IPolygonPointsService
{
    /// <summary>Список точек, который пересчитывается при каждом изменении точек или полигонов.</summary>
    IObservable<IReadOnlyList<PointRef>> PointsInPolygons(
        IObservable<IReadOnlyList<PlotPoint>> points,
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

    public IObservable<IReadOnlyList<PointRef>> PointsInPolygons(
        IObservable<IReadOnlyList<PlotPoint>> points,
        IObservable<IReadOnlyList<PlotPolygon>> polygons) =>
        // Switch вызываем явно из Rx.NET: у ReactiveUI.Binding есть одноимённое расширение, и короткая запись неоднозначна.
        Observable.Switch(points.CombineLatest(polygons, (p, g) => (Points: p, Polygons: g))
            .Throttle(Quiet, _throttle)
            .Select(input => Observable.Start(() => Compute(input.Points, input.Polygons), _background)));

    /// <summary>Сам расчёт — чистая функция, её удобно проверять отдельно.</summary>
    public static IReadOnlyList<PointRef> Compute(IReadOnlyList<PlotPoint> points, IReadOnlyList<PlotPolygon> polygons)
    {
        var rows = new List<PointRef>();
        if (polygons.Count == 0)
        {
            for (var i = 0; i < points.Count; i++)
                rows.Add(Row(points, i, ""));
            return rows;
        }

        // Полигоны не пересекаются и не вкладываются, поэтому точка попадает не больше чем в один.
        foreach (var polygon in polygons)
        {
            foreach (var i in PolygonGeometry.PointsInside(points, polygon.Vertices))
                rows.Add(Row(points, i, polygon.Name));
        }
        rows.Sort((a, b) => a.Number.CompareTo(b.Number));
        return rows;
    }

    private static PointRef Row(IReadOnlyList<PlotPoint> points, int index, string polygon)
    {
        var p = points[index];
        return new PointRef(index + 1, p.X, p.Y, p.C, polygon);
    }
}
