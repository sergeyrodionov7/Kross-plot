using System;
using System.Collections.Generic;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Threading;
using Avalonia.Media;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace CrossPlot.Chart;

/// <summary>
/// Реактивная модель интерфейса графика. Координатами владеет приложение через Source.
/// Контрол <see cref="CrossPlot"/> привязывается к её свойствам в XAML, а приложение подписывается на них через WhenAnyValue.
/// Свойства интерфейса меняются в UI-потоке, NotifyChanged вызывается из фоновых работ.
/// </summary>
/// <example>
/// <code>
/// &lt;chart:CrossPlot Frame="{Binding Chart.Frame}" Polygons="{Binding Chart.Polygons}" … /&gt;
/// chart.WhenAnyValue(x =&gt; x.PointsInPolygons).Subscribe(rows =&gt; …);
/// </code>
/// </example>
public sealed partial class CrossPlotModel : ReactiveObject, IDisposable
{
    private readonly IDisposable _panelSubscription;

    /// <summary>Подключает расчёт панели к кадрам и полигонам; отменяет старый запрос и проверяет актуальность результата перед показом.</summary>
    /// <param name="pointsService">Расчёт списка точек в полигонах; не задан — обычный (Throttle 50 мс, расчёт в фоне).</param>
    /// <param name="uiScheduler">Куда возвращать результаты фоновых расчётов; не задан — текущий контекст синхронизации.</param>
    public CrossPlotModel(IPolygonPointsService? pointsService = null, IScheduler? uiScheduler = null)
    {
        UiScheduler = uiScheduler
                      ?? (SynchronizationContext.Current is { } context
                          ? new SynchronizationContextScheduler(context)
                          : ImmediateScheduler.Instance);
        var inputs = this.WhenAnyValue(x => x.Frame)
            .CombineLatest(this.WhenAnyValue(x => x.Polygons), (frame, polygons) => (frame, polygons));
        var service = pointsService ?? new PolygonPointsService();
        _panelSubscription = Observable.Switch(inputs.Select(input => service.PointsInPolygons(
                Observable.Return(input.frame.Snapshot).Concat(Observable.Never<PointsSnapshot>()),
                Observable.Return(input.polygons).Concat(Observable.Never<IReadOnlyList<PlotPolygon>>()))
            .Select(rows => (input.frame, input.polygons, rows))))
            .ObserveOn(UiScheduler)
            .Where(result => ReferenceEquals(result.frame, Frame) && ReferenceEquals(result.polygons, Polygons))
            .Subscribe(result => PointsInPolygons = result.rows);
    }

    /// <summary>UI-поток модели: сюда возвращаются результаты фоновых расчётов.</summary>
    public IScheduler UiScheduler { get; }

    /// <summary>Наибольшее число точек приложения.</summary>
    public const int MaxPoints = 30_000;

    /// <summary>Координаты последнего опубликованного кадра.</summary>
    public IReadOnlyList<PlotPoint> Points => Frame.Snapshot.Points;

    /// <summary>Готовые полигоны. График добавляет и удаляет их сам, сюда приходит новый список.</summary>
    [Reactive]
    public partial IReadOnlyList<PlotPolygon> Polygons { get; set; } = [];

    /// <summary>Диапазон оси X; null — подобрать по данным.</summary>
    [Reactive]
    public partial AxisRange? XRange { get; set; }

    /// <summary>Диапазон оси Y; null — подобрать по данным.</summary>
    [Reactive]
    public partial AxisRange? YRange { get; set; }

    /// <summary>Название оси X.</summary>
    [Reactive]
    public partial string XTitle { get; set; } = CrossPlot.DefaultXTitle;

    /// <summary>Название оси Y.</summary>
    [Reactive]
    public partial string YTitle { get; set; } = CrossPlot.DefaultYTitle;

    /// <summary>Что делает мышь на графике: обычный режим, зум прямоугольником или рисование полигона.</summary>
    [Reactive]
    public partial CrossPlotMode Mode { get; set; }

    /// <summary>Цвет следующего полигона.</summary>
    [Reactive]
    public partial Color PolygonColor { get; set; } = Color.Parse("#FF8000");

    /// <summary>Шкала цвета точек по C.</summary>
    [Reactive]
    public partial ColorScale ColorScale { get; set; } = ColorScale.Rainbow;

    /// <summary>
    /// Точки в полигонах (полигонов нет — все точки). Пересчитывается в фоне при каждом изменении точек или полигонов;
    /// частые изменения склеиваются, устаревший расчёт отбрасывается.
    /// </summary>
    [Reactive]
    public partial IReadOnlyList<PointRef> PointsInPolygons { get; private set; } = [];

    /// <summary>Вернуть оси к подбору по данным: снова видны все точки.</summary>
    public void ResetAxes()
    {
        XRange = null;
        YRange = null;
    }

    /// <summary>Отключает источник точек и останавливает расчёт точек в полигонах.</summary>
    public void Dispose()
    {
        DisposeSource();
        _panelSubscription.Dispose();
    }
}
