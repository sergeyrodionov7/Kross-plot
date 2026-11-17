using System;
using Avalonia;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace CrossPlot.Chart;

/// <summary>Что делает мышь в области графика.</summary>
public enum CrossPlotMode
{
    /// <summary>Обычный режим: мышь правит только шкалу и подписи осей.</summary>
    Normal,

    /// <summary>Зум: протяжка мышью выделяет прямоугольник, он становится диапазонами обеих осей.</summary>
    Zoom,

    /// <summary>Рисование полигона: щелчки ставят вершины, Enter или «Замкнуть» замыкает, Esc отменяет.</summary>
    Polygon,
}

/// <summary>
/// Зум прямоугольником (T8, US-3, сценарий 3): в режиме Zoom пользователь протягивает мышь по области графика,
/// при отпускании XRange и YRange становятся границами прямоугольника. Размер графика не меняется.
/// Esc во время протяжки отменяет выделение; слишком маленький прямоугольник (меньше 5 px) не применяется.
/// </summary>
public partial class CrossPlot
{
    /// <summary>Что делает мышь: обычный режим, зум прямоугольником или рисование полигона. Привязка по умолчанию двусторонняя.</summary>
    public static readonly StyledProperty<CrossPlotMode> ModeProperty =
        AvaloniaProperty.Register<CrossPlot, CrossPlotMode>(nameof(Mode), CrossPlotMode.Normal, defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Меньше этого (по ширине или высоте, px) выделение считается случайным щелчком.</summary>
    private const double MinZoomSize = 5;


    private AxisMap? _map;
    private Point? _zoomStart;
    private Point _zoomEnd;

    /// <summary>Что делает мышь на графике.</summary>
    public CrossPlotMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    /// <summary>Идёт ли сейчас протяжка зума.</summary>
    internal bool IsZoomSelecting => _zoomStart is not null;

    /// <summary>Пиксель области графика, где лежит точка данных (x, y) — для тестов.</summary>
    internal Point DataToScreen(double x, double y) =>
        _map is { } map ? new Point(map.ToScreenX(x), map.ToScreenY(y)) : default;

    /// <summary>Нажатие в режиме зума внутри области графика: начинаем рисовать прямоугольник и захватываем мышь.</summary>
    private bool TryBeginZoom(Point p, PointerPressedEventArgs e)
    {
        if (Mode != CrossPlotMode.Zoom || _map is not { } map || !map.Plot.Contains(p))
            return false;
        _zoomStart = p;
        _zoomEnd = p;
        e.Pointer.Capture(this);
        Focus();
        return true;
    }

    /// <summary>Мышь двигается во время зума: тянем угол прямоугольника, не выпуская его за область графика.</summary>
    private bool ContinueZoom(Point p)
    {
        if (_zoomStart is null || _map is not { } map)
            return false;
        // Прямоугольник не выходит за область графика.
        _zoomEnd = new Point(Math.Clamp(p.X, map.Plot.Left, map.Plot.Right), Math.Clamp(p.Y, map.Plot.Top, map.Plot.Bottom));
        Redraw();
        return true;
    }

    /// <summary>
    /// Кнопку отпустили: прямоугольник становится диапазонами осей X и Y.
    /// Слишком маленький (меньше 5 px) считается случайным щелчком и не применяется.
    /// </summary>
    private bool EndZoom(PointerReleasedEventArgs e)
    {
        if (_zoomStart is not { } start || _map is not { } map)
            return false;
        _zoomStart = null;
        e.Pointer.Capture(null);
        Redraw();

        var rect = new Rect(start, _zoomEnd).Normalize();
        if (rect.Width < MinZoomSize || rect.Height < MinZoomSize)
            return true;

        XRange = new AxisRange(map.ToDataX(rect.Left), map.ToDataX(rect.Right));
        YRange = new AxisRange(map.ToDataY(rect.Bottom), map.ToDataY(rect.Top));
        return true;
    }

    /// <summary>Отменяет начатое выделение зума (Esc, смена режима, потеря мыши).</summary>
    private void CancelZoom()
    {
        if (_zoomStart is null)
            return;
        _zoomStart = null;
        Redraw();
    }

    /// <summary>Клавиши на графике: Esc отменяет протяжку зума, остальное — клавиши рисования полигона.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && IsZoomSelecting)
        {
            CancelZoom();
            e.Handled = true;
        }
        else if (HandlePolygonKey(e.Key))
        {
            e.Handled = true;
        }
    }

    /// <summary>Следит за сменой режима мыши: при уходе из режима недоделанное (зум, черновик полигона) отменяется.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ModeProperty)
        {
            // Ушли из режима — недоделанное (протяжка зума, черновик полигона) отменяется.
            CancelZoom();
            OnModeChangedForPolygons();
        }
    }
}
