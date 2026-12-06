using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Reactive.Subjects;
using System;
using System.Collections.Generic;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Threading;
using Avalonia.Media;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace CrossPlot.Chart;

/// <summary>Модель графика. Коллекцию точек меняют в UI-потоке.</summary>
public sealed partial class CrossPlotModel : ReactiveObject, IDisposable
{
    private readonly IDisposable _panelSubscription;
    private readonly IDisposable _panelInputs;
    private readonly Subject<(PlotPoint[] Points, IReadOnlyList<PlotPolygon> Polygons, long Version)> _panelRequests = new();
    private long _panelVersion;
    private bool _panelUpdateQueued;
    private bool _disposed;

    /// <summary>Подключает расчёт панели к кадрам и полигонам; отменяет старый запрос и проверяет актуальность результата перед показом.</summary>
    /// <param name="pointsService">Расчёт списка точек в полигонах; не задан — обычный (Throttle 50 мс, расчёт в фоне).</param>
    /// <param name="uiScheduler">Куда возвращать результаты фоновых расчётов; не задан — текущий контекст синхронизации.</param>
    public CrossPlotModel(IPolygonPointsService? pointsService = null, IScheduler? uiScheduler = null)
    {
        UiScheduler = uiScheduler
                      ?? (SynchronizationContext.Current is { } context
                          ? new SynchronizationContextScheduler(context)
                          : ImmediateScheduler.Instance);
        var service = pointsService ?? new PolygonPointsService();
        _panelSubscription = Observable.Switch(_panelRequests.Select(input => service.PointsInPolygons(
                Observable.Return<IReadOnlyList<PlotPoint>>(input.Points).Concat(Observable.Never<IReadOnlyList<PlotPoint>>()),
                Observable.Return(input.Polygons).Concat(Observable.Never<IReadOnlyList<PlotPolygon>>()))
            .Select(rows => (input.Version, Rows: rows))))
            .ObserveOn(UiScheduler)
            .Where(result => result.Version == _panelVersion)
            .Subscribe(result => PointsInPolygons = result.Rows);

        var changes = this.WhenAnyValue(x => x.Points)
            .Select(points => Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                handler => points.CollectionChanged += handler, handler => points.CollectionChanged -= handler)
                .Select(_ => true).StartWith(true));
        _panelInputs = Observable.Switch(changes)
            .CombineLatest(this.WhenAnyValue(x => x.Polygons), (_, _) => true)
            .Subscribe(_ => QueuePanelUpdate());
    }

    /// <summary>Копирует точки для фонового расчёта панели один раз за оборот UI, даже если изменился целый пакет.</summary>
    private void QueuePanelUpdate()
    {
        _panelVersion++;
        if (_panelUpdateQueued)
            return;

        _panelUpdateQueued = true;
        UiScheduler.Schedule(() =>
        {
            _panelUpdateQueued = false;
            if (!_disposed)
                _panelRequests.OnNext((Points.ToArray(), Polygons, _panelVersion));
        });
    }

    /// <summary>UI-поток модели: сюда возвращаются результаты фоновых расчётов.</summary>
    public IScheduler UiScheduler { get; }

    /// <summary>Наибольшее число точек приложения.</summary>
    public const int MaxPoints = 30_000;

    /// <summary>Текущий набор. Добавляйте и удаляйте точки из UI-потока.</summary>
    [Reactive]
    public partial ObservableCollection<PlotPoint> Points { get; set; } = [];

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
        if (_disposed)
            return;
        _disposed = true;
        _panelInputs.Dispose();
        _panelSubscription.Dispose();
        _panelRequests.Dispose();
    }
}
