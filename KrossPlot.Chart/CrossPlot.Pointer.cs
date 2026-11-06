using Avalonia.Input;

namespace KrossPlot.Chart;

/// <summary>
/// Разбор мыши: кто получает щелчок. Порядок важен: сначала шкала цвета (опоры и полоса),
/// затем крайние подписи осей, затем зум в области графика. Каждый обработчик отвечает true, если щелчок его.
/// </summary>
public partial class CrossPlot
{
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (TryBeginScaleInteraction(p, e) || TryBeginAxisEdit(p) || TryBeginZoom(p, e))
            e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (ContinueStopDrag(p) || ContinueZoom(p))
            return;

        Cursor = StopMarkerAt(p) is not null ? new Cursor(StandardCursorType.SizeWestEast)
            : IsOnScaleBar(p) || LabelAt(p) is not null ? new Cursor(StandardCursorType.Hand)
            : Mode == CrossPlotMode.Zoom && _map is { } map && map.Plot.Contains(p) ? new Cursor(StandardCursorType.Cross)
            : Cursor.Default;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (EndStopDrag(e) || EndZoom(e))
            e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = null;
        CancelZoom();
    }
}
