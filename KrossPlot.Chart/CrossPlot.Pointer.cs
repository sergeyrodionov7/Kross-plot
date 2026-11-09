using Avalonia.Input;

namespace KrossPlot.Chart;

/// <summary>
/// Разбор мыши: кто получает щелчок. Порядок важен: сначала шкала цвета (опоры и полоса),
/// затем крайние подписи осей, затем то, что делает текущий режим в области графика (зум или вершина полигона).
/// Правый щелчок по полигону — окошко «Удалить полигон». Каждый обработчик отвечает true, если щелчок его.
/// </summary>
public partial class CrossPlot
{
    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        var properties = e.GetCurrentPoint(this).Properties;

        if (properties.IsRightButtonPressed)
        {
            if (TryOpenPolygonMenu(p))
                e.Handled = true;
            return;
        }
        if (!properties.IsLeftButtonPressed)
            return;

        if (TryBeginScaleInteraction(p, e) || TryBeginAxisEdit(p) || TryBeginZoom(p, e) || TryAddVertex(p))
            e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (ContinueStopDrag(p) || ContinueZoom(p))
            return;
        TrackDraftHover(p);

        var inPlot = _map is { } map && map.Plot.Contains(p);
        Cursor = StopMarkerAt(p) is not null ? new Cursor(StandardCursorType.SizeWestEast)
            : IsOnScaleBar(p) || LabelAt(p) is not null ? new Cursor(StandardCursorType.Hand)
            : inPlot && Mode != CrossPlotMode.Normal ? new Cursor(StandardCursorType.Cross)
            : Cursor.Default;
    }

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (EndStopDrag(e) || EndZoom(e))
            e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = null;
        CancelZoom();
    }
}
