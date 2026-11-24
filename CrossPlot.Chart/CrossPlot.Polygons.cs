using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace CrossPlot.Chart;

/// <summary>
/// Полигоны на графике (T10, US-4, сценарии 1, 2 и 4).
/// В режиме Polygon щелчок по области графика ставит вершину — если она не нарушает правил (см. <see cref="PolygonGeometry"/>);
/// иначе вершина не ставится, а пользователь видит причину. Enter или кнопка «Замкнуть» замыкает полигон цветом
/// <see cref="PolygonColor"/>, Esc отменяет недорисованный, Backspace убирает последнюю вершину.
/// Правый щелчок по готовому полигону предлагает его удалить. Список полигонов — свойство <see cref="Polygons"/>.
/// </summary>
public partial class CrossPlot
{
    /// <summary>Готовые полигоны. Привязка по умолчанию двусторонняя: график добавляет и удаляет их сам.</summary>
    public static readonly StyledProperty<IReadOnlyList<PlotPolygon>> PolygonsProperty =
        AvaloniaProperty.Register<CrossPlot, IReadOnlyList<PlotPolygon>>(nameof(Polygons), [], defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Цвет следующего полигона.</summary>
    public static readonly StyledProperty<Color> PolygonColorProperty =
        AvaloniaProperty.Register<CrossPlot, Color>(nameof(PolygonColor), Color.Parse("#FF8000"), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Непрозрачность заливки полигона: точки под ним остаются видны.</summary>
    private const byte PolygonFillAlpha = 0x38;

    private readonly List<Vertex> _draft = [];
    private Point? _hover;
    private readonly StackPanel _draftBar;
    private Flyout? _polygonPopup;

    /// <summary>Готовые полигоны. Контрол сам заменяет список при замыкании и удалении — привязка двусторонняя.</summary>
    public IReadOnlyList<PlotPolygon> Polygons
    {
        get => GetValue(PolygonsProperty);
        set => SetValue(PolygonsProperty, value);
    }

    /// <summary>Цвет, которым будет замкнут следующий полигон.</summary>
    public Color PolygonColor
    {
        get => GetValue(PolygonColorProperty);
        set => SetValue(PolygonColorProperty, value);
    }

    /// <summary>Вершины недорисованного полигона (для тестов).</summary>
    internal IReadOnlyList<Vertex> DraftVertices => _draft;

    /// <summary>Последняя причина отказа при рисовании полигона; null — отказов не было.</summary>
    internal string? LastPolygonMessage { get; private set; }

    /// <summary>Содержимое открытого окошка полигона (для тестов: кнопка «Удалить»).</summary>
    internal Control? PolygonPopupContent => _polygonPopup?.Content as Control;

    /// <summary>Панель «Замкнуть / Отменить» над графиком, пока рисуется полигон.</summary>
    private StackPanel CreateDraftBar()
    {
        var close = new Button { Content = "Замкнуть полигон (Enter)" };
        close.Click += (_, _) => ClosePolygon();
        var cancel = new Button { Content = "Отменить (Esc)" };
        cancel.Click += (_, _) => CancelPolygon();
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            IsVisible = false,
            Children = { close, cancel },
        };
        return bar;
    }

    /// <summary>
    /// Ставит вершину в точку экрана <paramref name="screen"/>. Возвращает причину отказа или null.
    /// Открыт для тестов и для своего способа ввода вершин.
    /// </summary>
    internal string? AddVertexAt(Point screen)
    {
        if (_map is not { } map)
            return "График ещё не нарисован";
        var vertex = new Vertex(map.ToDataX(screen.X), map.ToDataY(screen.Y));
        var reason = PolygonGeometry.CheckNewVertex(_draft, vertex);
        if (reason is not null)
        {
            ShowPolygonMessage(reason);
            return reason;
        }
        _draft.Add(vertex);
        UpdateDraftBar();
        return null;
    }

    /// <summary>Замыкает недорисованный полигон. Возвращает причину отказа или null, если полигон добавлен.</summary>
    public string? ClosePolygon()
    {
        var reason = PolygonGeometry.CheckClose(_draft);
        if (reason is not null)
        {
            ShowPolygonMessage(reason);
            return reason;
        }
        if (Polygons.Any(p => p.Color == PolygonColor))
        {
            ShowPolygonMessage("Этот цвет уже занят другим полигоном");
            return LastPolygonMessage;
        }
        var polygon = new PlotPolygon(NextName(), _draft.ToArray(), PolygonColor);
        Polygons = [.. Polygons, polygon];
        foreach (var color in ChartPalette.Colors)
        {
            if (Polygons.All(p => p.Color != color))
            {
                PolygonColor = color;
                break;
            }
        }
        _draft.Clear();
        LastPolygonMessage = null;
        UpdateDraftBar();
        return null;
    }

    /// <summary>Отменяет недорисованный полигон.</summary>
    public void CancelPolygon()
    {
        if (_draft.Count == 0)
            return;
        _draft.Clear();
        UpdateDraftBar();
    }

    /// <summary>Удаляет полигон: он исчезает с графика и из списка.</summary>
    public void DeletePolygon(PlotPolygon polygon)
    {
        Polygons = Polygons.Where(p => !ReferenceEquals(p, polygon)).ToArray();
        ClosePolygonPopup();
    }

    /// <summary>Свободное имя: A, B … Z, затем P27, P28 …</summary>
    private string NextName()
    {
        var used = Polygons.Select(p => p.Name).ToHashSet();
        for (var c = 'A'; c <= 'Z'; c++)
        {
            if (!used.Contains(c.ToString()))
                return c.ToString();
        }
        for (var n = 27; ; n++)
        {
            if (!used.Contains("P" + n))
                return "P" + n;
        }
    }

    /// <summary>Щелчок в режиме полигона: ставит вершину в точку щелчка. true — щелчок обработан здесь (даже если вершину не приняли).</summary>
    private bool TryAddVertex(Point p)
    {
        if (Mode != CrossPlotMode.Polygon || _map is not { } map || !map.Plot.Contains(p))
            return false;
        Focus();
        AddVertexAt(p);
        return true;
    }

    /// <summary>Правый щелчок по полигону: окошко «Удалить полигон …». Сверху — последний нарисованный.</summary>
    private bool TryOpenPolygonMenu(Point p)
    {
        if (PolygonAt(p) is not { } polygon)
            return false;
        ClosePolygonPopup();
        var delete = new Button { Content = $"Удалить полигон {polygon.Name}" };
        delete.Click += (_, _) => DeletePolygon(polygon);
        _polygonPopup = new Flyout { Placement = PlacementMode.Bottom, Content = delete };
        _polygonPopup.ShowAt(this, showAtPointer: true);
        return true;
    }

    /// <summary>Какой полигон под точкой экрана (для правого щелчка и тестов).</summary>
    internal PlotPolygon? PolygonAt(Point screen)
    {
        if (_map is not { } map || !map.Plot.Contains(screen))
            return null;
        var x = map.ToDataX(screen.X);
        var y = map.ToDataY(screen.Y);
        return Polygons.LastOrDefault(polygon => PolygonGeometry.Contains(polygon.Vertices, x, y));
    }

    /// <summary>Клавиши, пока рисуется полигон: Enter — замкнуть, Esc — отменить, Backspace — убрать последнюю вершину. true — клавиша обработана.</summary>
    private bool HandlePolygonKey(Key key)
    {
        if (_draft.Count == 0)
            return false;
        switch (key)
        {
            case Key.Enter:
                ClosePolygon();
                return true;
            case Key.Escape:
                CancelPolygon();
                return true;
            case Key.Back:
                _draft.RemoveAt(_draft.Count - 1);
                UpdateDraftBar();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Запоминает положение мыши, чтобы протянуть пунктир от последней вершины. Всегда возвращает false: курсор настраивается дальше как обычно.</summary>
    private bool TrackDraftHover(Point p)
    {
        if (_draft.Count == 0)
            return false;
        _hover = p;
        Redraw();
        return false; // курсор и прочее обрабатываются как обычно
    }

    /// <summary>Показывает у курсора, почему вершину или полигон не приняли, и запоминает причину для тестов.</summary>
    private void ShowPolygonMessage(string message)
    {
        LastPolygonMessage = message;
        ClosePolygonPopup();
        _polygonPopup = new Flyout
        {
            Placement = PlacementMode.Bottom,
            Content = new TextBlock { Text = message, MaxWidth = 280, TextWrapping = TextWrapping.Wrap },
        };
        _polygonPopup.ShowAt(this, showAtPointer: true);
    }

    /// <summary>Закрывает окошко полигона (сообщение или «Удалить полигон»), если оно открыто.</summary>
    private void ClosePolygonPopup()
    {
        _polygonPopup?.Hide();
        _polygonPopup = null;
    }

    /// <summary>Показывает панель «Замкнуть / Отменить», пока есть недорисованный полигон, и перерисовывает график.</summary>
    private void UpdateDraftBar()
    {
        _draftBar.IsVisible = _draft.Count > 0;
        if (_draft.Count == 0)
            _hover = null;
        InvalidateArrange();
        Redraw();
    }

    /// <summary>Вышли из режима полигона — недорисованный полигон отменяется.</summary>
    private void OnModeChangedForPolygons()
    {
        if (Mode != CrossPlotMode.Polygon)
            CancelPolygon();
    }

    /// <summary>Пересчитывает вершину полигона из координат данных в пиксели экрана.</summary>
    private static Point ToScreen(AxisMap map, Vertex v) => new(map.ToScreenX(v.X), map.ToScreenY(v.Y));
}
