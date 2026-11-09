using System;
using System.Collections.Generic;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Threading;
using Avalonia.Media;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace KrossPlot.Chart;

/// <summary>
/// Реактивная модель кросс-плота (ТЗ v2, п. 5; ADR-2) — источник правды для графика.
/// Контрол <see cref="CrossPlot"/> привязывается к её свойствам в XAML, а приложение подписывается на них через WhenAnyValue.
/// Все свойства меняются в UI-потоке.
/// </summary>
/// <example>
/// <code>
/// &lt;chart:CrossPlot Points="{Binding Chart.Points}" Polygons="{Binding Chart.Polygons}" … /&gt;
/// chart.WhenAnyValue(x =&gt; x.PointsInPolygons).Subscribe(rows =&gt; …);
/// </code>
/// </example>
public sealed partial class CrossPlotModel : ReactiveObject, IDisposable
{
    private readonly IDisposable _panelSubscription;

    /// <param name="pointsService">Расчёт списка точек в полигонах; не задан — обычный (Throttle 50 мс, расчёт в фоне).</param>
    /// <param name="uiScheduler">Куда возвращать результаты фоновых расчётов; не задан — текущий контекст синхронизации.</param>
    /// <param name="frameScheduler">Часы, по которым изменения из <see cref="Connect"/> склеиваются в пачки; в тестах — виртуальные.</param>
    public CrossPlotModel(IPolygonPointsService? pointsService = null, IScheduler? uiScheduler = null,
        IScheduler? frameScheduler = null)
    {
        UiScheduler = uiScheduler
                      ?? (SynchronizationContext.Current is { } context
                          ? new SynchronizationContextScheduler(context)
                          : ImmediateScheduler.Instance);
        _frameScheduler = frameScheduler ?? DefaultScheduler.Instance;
        _panelSubscription = (pointsService ?? new PolygonPointsService())
            .PointsInPolygons(this.WhenAnyValue(x => x.Points), this.WhenAnyValue(x => x.Polygons))
            .ObserveOn(UiScheduler)
            .Subscribe(rows => PointsInPolygons = rows);
    }

    /// <summary>UI-поток модели: сюда возвращаются результаты фоновых расчётов.</summary>
    public IScheduler UiScheduler { get; }

    /// <summary>Точки графика.</summary>
    [Reactive]
    public partial IReadOnlyList<PlotPoint> Points { get; set; } = [];

    /// <summary>Номера точек (с 0), которые сейчас не рисуются — например, их пересчитывает скрипт.</summary>
    [Reactive]
    public partial IReadOnlySet<int> HiddenPoints { get; set; } = new HashSet<int>();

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
        Disconnect();
        _panelSubscription.Dispose();
        _rejected.OnCompleted();
    }
}
