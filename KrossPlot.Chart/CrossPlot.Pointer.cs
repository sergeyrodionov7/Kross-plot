using Avalonia.Input;

namespace KrossPlot.Chart;

/// <summary>
/// Разбор мыши: кто получает щелчок. Порядок важен: сначала шкала цвета (опоры и полоса),
/// затем крайние подписи осей. Каждый обработчик отвечает true, если щелчок его.
/// </summary>
public partial class CrossPlot
{
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (TryBeginScaleInteraction(p, e) || TryBeginAxisEdit(p))
            e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (ContinueStopDrag(p))
            return;

        Cursor = StopMarkerAt(p) is not null ? new Cursor(StandardCursorType.SizeWestEast)
            : IsOnScaleBar(p) || LabelAt(p) is not null ? new Cursor(StandardCursorType.Hand)
            : Cursor.Default;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (EndStopDrag(e))
            e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = null;
    }
}
