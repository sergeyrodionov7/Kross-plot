using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace KrossPlot.Chart;

/// <summary>
/// Правка цветовой шкалы мышью (T6, US-2, сценарии 2 и 3):
/// — треугольник опоры можно тащить влево-вправо, точки перекрашиваются сразу;
/// — щелчок по треугольнику открывает палитру: другой цвет или «Удалить опору» (последнюю удалить нельзя);
/// — щелчок по полосе добавляет опору в этом месте (не больше 10) и сразу открывает палитру.
/// </summary>
public partial class CrossPlot
{

    /// <summary>Сдвиг мыши в пикселях, после которого щелчок по опоре считается перетаскиванием.</summary>
    private const double DragThreshold = 3;

    /// <summary>Перетаскивание опоры: какую опору тащим, где нажали и сдвинулась ли мышь заметно.</summary>
    private sealed class StopDrag(int index, Point start)
    {
        public int Index { get; set; } = index;
        public Point Start { get; } = start;
        public bool Moved { get; set; }
    }

    private Rect _scaleBar;
    private StopDrag? _drag;
    private Flyout? _stopMenu;

    /// <summary>Где полоса шкалы после последней отрисовки (для тестов).</summary>
    internal Rect ScaleBarArea => _scaleBar;

    /// <summary>Центр треугольника опоры номер <paramref name="index"/> (для тестов).</summary>
    internal Point StopMarkerCenter(int index) =>
        new(PositionToX(ColorScale.Stops[index].Position), _scaleBar.Top - 4);

    /// <summary>Открыто ли окошко палитры опоры.</summary>
    internal bool IsStopMenuOpen => _stopMenu?.IsOpen == true;

    /// <summary>Содержимое открытого окошка опоры (для тестов: найти кнопки палитры и «Удалить»).</summary>
    internal Control? StopMenuContent => _stopMenu?.Content as Control;

    /// <summary>Последнее сообщение об отказе (например, «не больше 10 опор»); null — отказов не было.</summary>
    internal string? LastScaleMessage { get; private set; }

    /// <summary>Положение на шкале (0–100) → координата X на экране.</summary>
    private double PositionToX(double position) => _scaleBar.Left + position / 100 * _scaleBar.Width;

    /// <summary>Координата X на экране → положение на шкале (0–100); за краями полосы — 0 или 100.</summary>
    private double XToPosition(double x) =>
        _scaleBar.Width > 0 ? Math.Clamp((x - _scaleBar.Left) / _scaleBar.Width * 100, 0, 100) : 0;

    /// <summary>Номер опоры, чей треугольник под мышью; при нескольких рядом — ближайшая.</summary>
    private int? StopMarkerAt(Point p)
    {
        if (_scaleBar.Width <= 0 || p.Y < _scaleBar.Top - 11 || p.Y > _scaleBar.Top + 2)
            return null;
        int? best = null;
        var bestDistance = 7.0;
        for (var i = 0; i < ColorScale.Stops.Count; i++)
        {
            var distance = Math.Abs(PositionToX(ColorScale.Stops[i].Position) - p.X);
            if (distance <= bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }
        return best;
    }

    /// <summary>Попала ли точка экрана на полосу шкалы (с запасом в 2 px сверху и снизу).</summary>
    private bool IsOnScaleBar(Point p) => _scaleBar.Width > 0 && _scaleBar.Inflate(new Thickness(0, 2)).Contains(p);

    /// <summary>
    /// Нажатие мыши на шкале: по треугольнику опоры — начать перетаскивание, по полосе — добавить опору.
    /// true — нажатие обработано здесь.
    /// </summary>
    private bool TryBeginScaleInteraction(Point p, PointerPressedEventArgs e)
    {
        if (StopMarkerAt(p) is { } index)
        {
            _drag = new StopDrag(index, p);
            e.Pointer.Capture(this);
            return true;
        }
        if (IsOnScaleBar(p))
        {
            AddStopAt(XToPosition(p.X));
            return true;
        }
        return false;
    }

    /// <summary>
    /// Мышь двигается с зажатой кнопкой: тащим опору, точки перекрашиваются сразу.
    /// Пока сдвиг меньше 3 px, это ещё щелчок, а не перетаскивание.
    /// </summary>
    private bool ContinueStopDrag(Point p)
    {
        if (_drag is not { } drag)
            return false;
        if (!drag.Moved && Math.Abs(p.X - drag.Start.X) < DragThreshold)
            return true;

        drag.Moved = true;
        var (scale, index) = ColorScale.WithMoved(drag.Index, XToPosition(p.X));
        drag.Index = index;
        ColorScale = scale;
        return true;
    }

    /// <summary>Кнопку отпустили: если опору не сдвинули, это был щелчок — открываем палитру опоры.</summary>
    private bool EndStopDrag(PointerReleasedEventArgs e)
    {
        if (_drag is not { } drag)
            return false;
        _drag = null;
        e.Pointer.Capture(null);
        if (!drag.Moved)
            OpenStopMenu(drag.Index);
        return true;
    }

    /// <summary>Добавляет опору цвета, который сейчас на шкале в этом месте, и открывает палитру, чтобы его выбрать.</summary>
    internal void AddStopAt(double position)
    {
        var scale = ColorScale;
        if (!scale.CanAdd)
        {
            ShowScaleMessage($"Не больше {ColorScale.MaxStops} опорных точек: удалите одну, чтобы добавить новую.");
            return;
        }
        var (added, index) = scale.WithAdded(new ColorStop(position, scale.ColorAt(position)));
        ColorScale = added;
        OpenStopMenu(index);
    }

    /// <summary>Показывает над курсором, почему действие со шкалой не выполнено, и запоминает текст для тестов.</summary>
    private void ShowScaleMessage(string message)
    {
        LastScaleMessage = message;
        CloseStopMenu();
        _stopMenu = new Flyout
        {
            Placement = PlacementMode.Top,
            Content = new TextBlock { Text = message, MaxWidth = 280, TextWrapping = TextWrapping.Wrap },
        };
        _stopMenu.ShowAt(this, showAtPointer: true);
    }

    /// <summary>Окошко опоры: значение C, палитра цветов и кнопка удаления.</summary>
    private void OpenStopMenu(int index)
    {
        CloseStopMenu();
        var stop = ColorScale.Stops[index];

        var swatches = new UniformGrid { Columns = 8 };
        foreach (var color in ChartPalette.Colors)
        {
            var swatch = new Button
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(2),
                Padding = default,
                Background = new SolidColorBrush(color),
                BorderBrush = color == stop.Color ? Brushes.Black : Brushes.Gray,
                BorderThickness = new Thickness(color == stop.Color ? 2 : 1),
            };
            ToolTip.SetTip(swatch, color.ToString());
            swatch.Click += (_, _) =>
            {
                ColorScale = ColorScale.WithColor(index, color);
                CloseStopMenu();
            };
            swatches.Children.Add(swatch);
        }

        var canRemove = ColorScale.CanRemove;
        var remove = new Button { Content = "Удалить опору", IsEnabled = canRemove, HorizontalAlignment = HorizontalAlignment.Left };
        remove.Click += (_, _) =>
        {
            ColorScale = ColorScale.WithRemoved(index);
            CloseStopMenu();
        };

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = $"Опора шкалы: C = {stop.Position.ToString("0.#", CultureInfo.CurrentCulture)}" });
        panel.Children.Add(swatches);
        panel.Children.Add(remove);
        if (!canRemove)
            panel.Children.Add(new TextBlock { Text = "Последнюю опору удалить нельзя — шкала будет сплошного цвета.", FontSize = 11, Foreground = Brushes.Gray });

        _stopMenu = new Flyout { Placement = PlacementMode.Top, Content = panel };
        _stopMenu.ShowAt(this, showAtPointer: true);
    }

    /// <summary>Закрывает окошко опоры (палитру или сообщение), если оно открыто.</summary>
    private void CloseStopMenu()
    {
        _stopMenu?.Hide();
        _stopMenu = null;
    }
}
