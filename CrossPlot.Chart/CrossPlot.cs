using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace CrossPlot.Chart;

/// <summary>
/// Контрол кросс-плота. Рисует оси с делениями 1·2·5×10ⁿ, сетку, подписи,
/// все точки за один проход через SkiaSharp и под графиком — цветовую шкалу значения C.
/// Цвет точки берётся из шкалы по её C. Диапазоны осей — XRange и YRange; пока они не заданы,
/// подбираются по данным. Крайнюю подпись оси можно щёлкнуть и ввести новое значение.
/// Единственный дочерний элемент контрола — поле ввода, которое появляется поверх подписи.
/// </summary>
public partial class CrossPlot : Control
{
    /// <summary>Точки и скрытие одного состояния. При наличии кадра он используется для отрисовки.</summary>
    public static readonly StyledProperty<PlotFrame?> FrameProperty =
        AvaloniaProperty.Register<CrossPlot, PlotFrame?>(nameof(Frame));

    /// <summary>Согласованный кадр, опубликованный моделью источника.</summary>
    public PlotFrame? Frame
    {
        get => GetValue(FrameProperty);
        set => SetValue(FrameProperty, value);
    }

    private IReadOnlyList<PlotPoint> DisplayPoints => Frame?.Snapshot.Points ?? Points ?? [];

    /// <summary>Представляет график в дереве доступности. Точки рисуются через Skia внутри одного контрола.</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);

    /// <summary>Точки графика; C — от 0 до 100.</summary>
    public static readonly StyledProperty<IReadOnlyList<PlotPoint>?> PointsProperty =
        AvaloniaProperty.Register<CrossPlot, IReadOnlyList<PlotPoint>?>(nameof(Points));

    /// <summary>Фон контрола.</summary>
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<CrossPlot, IBrush?>(nameof(Background), Brushes.White);

    /// <summary>Диапазон оси X; null — подобрать по данным. Привязка по умолчанию двусторонняя.</summary>
    public static readonly StyledProperty<AxisRange?> XRangeProperty =
        AvaloniaProperty.Register<CrossPlot, AxisRange?>(nameof(XRange), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Диапазон оси Y; null — подобрать по данным. Привязка по умолчанию двусторонняя.</summary>
    public static readonly StyledProperty<AxisRange?> YRangeProperty =
        AvaloniaProperty.Register<CrossPlot, AxisRange?>(nameof(YRange), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Цвет осей, делений и подписей.</summary>
    public static readonly StyledProperty<IBrush> ForegroundProperty =
        AvaloniaProperty.Register<CrossPlot, IBrush>(nameof(Foreground), new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)));

    /// <summary>Размер шрифта подписей, px.</summary>
    public static readonly StyledProperty<double> FontSizeProperty =
        AvaloniaProperty.Register<CrossPlot, double>(nameof(FontSize), 12);

    /// <summary>Номера точек (с 0), которые сейчас не показываются: их пересчитывает скрипт (US-5, сценарий 1).</summary>
    public static readonly StyledProperty<IReadOnlySet<int>?> HiddenPointsProperty =
        AvaloniaProperty.Register<CrossPlot, IReadOnlySet<int>?>(nameof(HiddenPoints));

    /// <summary>Номера точек (с 0), которые сейчас не рисуются.</summary>
    public IReadOnlySet<int>? HiddenPoints
    {
        get => GetValue(HiddenPointsProperty);
        set => SetValue(HiddenPointsProperty, value);
    }

    /// <summary>Шкала цвета по C. Привязка по умолчанию двусторонняя: пользователь правит опоры под графиком.</summary>
    public static readonly StyledProperty<ColorScale> ColorScaleProperty =
        AvaloniaProperty.Register<CrossPlot, ColorScale>(nameof(ColorScale), ColorScale.Rainbow, defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Высота полосы цветовой шкалы, px.</summary>
    private const double ScaleBarHeight = 14;

    /// <summary>Отступ шкалы от подписей оси X, px (в нём же помещаются треугольники опор).</summary>
    private const double ScaleGap = 22;

    /// <summary>Значения C, подписанные под шкалой.</summary>
    private static readonly double[] ScaleLabels = [0, 20, 40, 60, 80, 100];

    /// <summary>Длина чёрточки деления, px.</summary>
    private const double TickLength = 5;

    /// <summary>Зазор между чёрточкой и подписью, px.</summary>
    private const double LabelGap = 4;

    /// <summary>Поле вокруг всего графика, px.</summary>
    private const double Padding = 10;

    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xE6)), 1);

    /// <summary>Общая настройка контрола: какие свойства требуют перерисовки и что график может получать фокус.</summary>
    static CrossPlot()
    {
        AffectsRender<CrossPlot>(PointsProperty, BackgroundProperty, ForegroundProperty, FontSizeProperty, ColorScaleProperty, XRangeProperty, YRangeProperty,
            PolygonsProperty, PolygonColorProperty, XTitleProperty, YTitleProperty, HiddenPointsProperty, FrameProperty);
        // Щелчок по графику забирает фокус: так до контрола доходит Esc (отменить выделение зума).
        FocusableProperty.OverrideDefaultValue<CrossPlot>(true);
    }

    /// <summary>Фон всего контрола. Нужен и для того, чтобы щелчки по пустому месту доходили до контрола.</summary>
    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    /// <summary>Диапазон оси X; null — подобрать по данным.</summary>
    public AxisRange? XRange
    {
        get => GetValue(XRangeProperty);
        set => SetValue(XRangeProperty, value);
    }

    /// <summary>Диапазон оси Y; null — подобрать по данным.</summary>
    public AxisRange? YRange
    {
        get => GetValue(YRangeProperty);
        set => SetValue(YRangeProperty, value);
    }

    /// <summary>Цветовая шкала значения C (1–10 опор). По умолчанию — радуга из 7 опор.</summary>
    public ColorScale ColorScale
    {
        get => GetValue(ColorScaleProperty);
        set => SetValue(ColorScaleProperty, value);
    }

    /// <summary>Точки графика. null или пустой список — пустой график с осями 0…1.</summary>
    public IReadOnlyList<PlotPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    /// <summary>Цвет осей, делений и подписей.</summary>
    public IBrush Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    /// <summary>Размер шрифта подписей, px.</summary>
    public double FontSize
    {
        get => GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    /// <summary>
    /// Рисует график: фон, сетку и подписи осей, названия осей, цветовую шкалу,
    /// затем точки (операцией Skia) и поверх них — полигоны и рамку зума.
    /// </summary>
    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (Background is { } background)
            context.FillRectangle(background, bounds);

        var points = DisplayPoints;
        var (xAxis, yAxis) = AxesFor(points, XRange, YRange);
        var xLabels = Labels(xAxis);
        var yLabels = Labels(yAxis);

        var plot = PlotArea(bounds, xLabels, yLabels);
        if (plot.Width < 20 || plot.Height < 20)
            return;

        var map = new AxisMap(plot, xAxis, yAxis);
        DrawGridAndTicks(context, plot, map, xAxis, yAxis, xLabels, yLabels);
        RememberEditableLabels(plot, map, xLabels, yLabels);
        DrawAxisTitles(context, bounds, plot, XLabelHeight(xLabels));
        RememberEditableTitles();
        _scaleBar = ScaleBarRect(plot, xLabels);
        DrawColorScale(context, _scaleBar);

        if (points.Count > 0)
            context.Custom(new PointsDrawOperation(bounds, plot, CacheFor(points, ColorScale), map, this));

        _map = map;
        // Полигоны, черновик и рамка зума — второй операцией Skia, строго после точек (см. CrossPlot.Overlay.cs).
        context.Custom(new OverlayDrawOperation(bounds, BuildOverlay(map)));
    }

    /// <summary>Высота строки подписей оси X; если подписей нет — по размеру шрифта.</summary>
    private double XLabelHeight((double, FormattedText Text)[] xLabels) =>
        xLabels.Length > 0 ? xLabels[0].Text.Height : FontSize;

    /// <summary>Где лежит полоса шкалы: под подписями и названием оси X, на всю ширину области графика.</summary>
    private Rect ScaleBarRect(Rect plot, (double, FormattedText Text)[] xLabels)
    {
        var top = plot.Bottom + TickLength + LabelGap + XLabelHeight(xLabels) + TitleGap + TitleHeight + ScaleGap;
        return new Rect(plot.Left, top, plot.Width, ScaleBarHeight);
    }

    /// <summary>Полоса шкалы с градиентом через опоры, отметки опор над ней и подписи 0, 20 … 100 под ней.</summary>
    private void DrawColorScale(DrawingContext context, Rect bar)
    {
        var scale = ColorScale;
        var gradient = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
        };
        // Градиент Avalonia смешивает R, G, B линейно — так же, как ColorScale.ColorAt, поэтому полоса и точки совпадают по цвету.
        foreach (var stop in scale.Stops)
            gradient.GradientStops.Add(new GradientStop(stop.Color, stop.Position / 100));
        context.FillRectangle(gradient, bar);
        context.DrawRectangle(null, new Pen(Foreground, 1), bar);

        // Отметка каждой опоры — треугольник над полосой.
        foreach (var stop in scale.Stops)
        {
            var x = bar.Left + stop.Position / 100 * bar.Width;
            var marker = new StreamGeometry();
            using (var g = marker.Open())
            {
                g.BeginFigure(new Point(x, bar.Top - 1), true);
                g.LineTo(new Point(x - 5, bar.Top - 8));
                g.LineTo(new Point(x + 5, bar.Top - 8));
                g.EndFigure(true);
            }
            context.DrawGeometry(new SolidColorBrush(stop.Color), new Pen(Foreground, 1), marker);
        }

        var typeface = new Typeface(FontFamily.Default);
        var tickPen = new Pen(Foreground, 1);
        foreach (var value in ScaleLabels)
        {
            var x = Math.Round(bar.Left + value / 100 * bar.Width) + 0.5;
            context.DrawLine(tickPen, new Point(x, bar.Bottom), new Point(x, bar.Bottom + TickLength - 1));
            var text = new FormattedText(value.ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, FontSize, Foreground);
            context.DrawText(text, new Point(x - text.Width / 2, bar.Bottom + TickLength));
        }

        var title = new FormattedText("C", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), FontSize, Foreground);
        context.DrawText(title, new Point(bar.Right + LabelGap, bar.Top + (bar.Height - title.Height) / 2));
    }

    /// <summary>
    /// Деления осей: заданный диапазон берётся как есть, незаданный — по данным; без данных — 0…1.
    /// </summary>
    internal static (NiceAxis X, NiceAxis Y) AxesFor(IReadOnlyList<PlotPoint> points, AxisRange? xRange, AxisRange? yRange)
    {
        var (autoX, autoY) = xRange is null || yRange is null ? AutoAxes(points) : default;
        return (xRange is { } x ? NiceAxis.ForRange(x) : autoX, yRange is { } y ? NiceAxis.ForRange(y) : autoY);
    }

    /// <summary>Оси по данным: находит наименьшие и наибольшие X и Y и подбирает «круглые» деления. Без точек — 0…1.</summary>
    private static (NiceAxis X, NiceAxis Y) AutoAxes(IReadOnlyList<PlotPoint> points)
    {
        if (points.Count == 0)
            return (new NiceAxis(0, 1, 0.2), new NiceAxis(0, 1, 0.2));

        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            if (p.X < minX) minX = p.X;
            if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
        }
        return (NiceAxis.FromData(minX, maxX), NiceAxis.FromData(minY, maxY));
    }

    /// <summary>Готовит текст подписи для каждого деления оси.</summary>
    private (double Value, FormattedText Text)[] Labels(NiceAxis axis)
    {
        var ticks = axis.Ticks();
        var typeface = new Typeface(FontFamily.Default);
        var labels = new (double, FormattedText)[ticks.Count];
        for (var i = 0; i < ticks.Count; i++)
        {
            var text = axis.Format(ticks[i], CultureInfo.CurrentCulture);
            labels[i] = (ticks[i], new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, FontSize, Foreground));
        }
        return labels;
    }

    /// <summary>
    /// Прямоугольник под точки: слева место под название и подписи Y, снизу — под подписи и название X и цветовую шкалу.
    /// </summary>
    private Rect PlotArea(Rect bounds, (double, FormattedText Text)[] xLabels, (double, FormattedText Text)[] yLabels)
    {
        double yLabelWidth = 0, labelHeight = 0;
        foreach (var (_, text) in yLabels)
        {
            yLabelWidth = Math.Max(yLabelWidth, text.Width);
            labelHeight = Math.Max(labelHeight, text.Height);
        }
        var lastXLabelHalf = xLabels.Length > 0 ? xLabels[^1].Text.Width / 2 : 0;

        var titleArea = TitleHeight + TitleGap;          // название оси поперёк неё
        var left = Padding + titleArea + yLabelWidth + LabelGap + TickLength;
        var top = Padding + labelHeight / 2;             // верхняя подпись Y выступает на полстроки
        var right = Padding + Math.Max(lastXLabelHalf, labelHeight / 2);
        var scaleArea = ScaleGap + ScaleBarHeight + TickLength + labelHeight; // полоса шкалы и подписи под ней
        var bottom = Padding + labelHeight + LabelGap + TickLength + titleArea + scaleArea;
        return new Rect(left, top, Math.Max(0, bounds.Width - left - right), Math.Max(0, bounds.Height - top - bottom));
    }

    /// <summary>Рисует сетку, чёрточки делений, подписи под осью X и слева от оси Y и рамку области графика.</summary>
    private void DrawGridAndTicks(DrawingContext context, Rect plot, AxisMap map, NiceAxis xAxis, NiceAxis yAxis,
        (double Value, FormattedText Text)[] xLabels, (double Value, FormattedText Text)[] yLabels)
    {
        var axisPen = new Pen(Foreground, 1);

        foreach (var (value, text) in xLabels)
        {
            var x = Math.Round(map.ToScreenX(value)) + 0.5; // +0.5 — чтобы линия толщиной 1 px не размывалась
            context.DrawLine(GridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            context.DrawLine(axisPen, new Point(x, plot.Bottom), new Point(x, plot.Bottom + TickLength));
            context.DrawText(text, new Point(x - text.Width / 2, plot.Bottom + TickLength + LabelGap));
        }

        foreach (var (value, text) in yLabels)
        {
            var y = Math.Round(map.ToScreenY(value)) + 0.5;
            context.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            context.DrawLine(axisPen, new Point(plot.Left - TickLength, y), new Point(plot.Left, y));
            context.DrawText(text, new Point(plot.Left - TickLength - LabelGap - text.Width, y - text.Height / 2));
        }

        context.DrawRectangle(null, axisPen, plot);
        // Названия осей рисует DrawAxisTitles (CrossPlot.AxisTitles.cs).
    }

    /// <summary>Пересчёт координат данных в пиксели области графика (ось Y направлена вверх).</summary>
    internal readonly record struct AxisMap(Rect Plot, NiceAxis X, NiceAxis Y)
    {
        /// <summary>Значение X → пиксель по горизонтали.</summary>
        public double ToScreenX(double x) => Plot.Left + (x - X.Min) / (X.Max - X.Min) * Plot.Width;

        /// <summary>Значение Y → пиксель по вертикали (больше Y — выше на экране).</summary>
        public double ToScreenY(double y) => Plot.Bottom - (y - Y.Min) / (Y.Max - Y.Min) * Plot.Height;

        /// <summary>Обратный пересчёт: пиксель области графика → значение X.</summary>
        public double ToDataX(double screenX) => X.Min + (screenX - Plot.Left) / Plot.Width * (X.Max - X.Min);

        /// <summary>Обратный пересчёт: пиксель области графика → значение Y.</summary>
        public double ToDataY(double screenY) => Y.Min + (Plot.Bottom - screenY) / Plot.Height * (Y.Max - Y.Min);
    }

    /// <summary>
    /// Неизменные между кадрами данные отрисовки: для каждой точки — какой кусок картинки-штампа брать и каким цветом.
    /// Пересоздаются, только когда меняется список точек, шкала цвета или набор скрытых точек.
    /// </summary>
    private sealed class PointsCache(IReadOnlyList<PlotPoint> source, ColorScale scale, IReadOnlySet<int>? hidden,
        SKRect[] spriteRects, SKColor[] colors)
    {
        public IReadOnlyList<PlotPoint> Source { get; } = source;
        public ColorScale Scale { get; } = scale;
        public IReadOnlySet<int>? Hidden { get; } = hidden;
        public SKRect[] SpriteRects { get; } = spriteRects;
        public SKColor[] Colors { get; } = colors;
    }

    private PointsCache? _cache;

    /// <summary>
    /// Данные для отрисовки точек: цвет каждой точки и кусок штампа.
    /// Пересчитываются, только если сменились точки, шкала или скрытые точки; иначе берётся прошлый кэш.
    /// </summary>
    private PointsCache CacheFor(IReadOnlyList<PlotPoint> points, ColorScale scale)
    {
        var hidden = Frame?.HiddenIndices ?? HiddenPoints;
        if (_cache is { } cache && ReferenceEquals(cache.Source, points) && ReferenceEquals(cache.Scale, scale)
            && ReferenceEquals(cache.Hidden, hidden))
            return cache;

        // Кусок штампа один и тот же; если поменялась только шкала, массив кусков берём из прошлого кэша.
        var rects = _cache is { } old && old.SpriteRects.Length == points.Count ? old.SpriteRects : new SKRect[points.Count];
        Array.Fill(rects, PointSprite.SourceRect);
        var colors = new SKColor[points.Count];
        for (var i = 0; i < points.Count; i++)
        {
            var c = scale.ColorAt(points[i].C);
            colors[i] = new SKColor(c.R, c.G, c.B);
        }
        // Скрытая точка (её сейчас пересчитывает скрипт) рисуется прозрачной: штамп умножается на цвет с нулевой непрозрачностью.
        if (hidden is not null)
        {
            foreach (var i in hidden)
            {
                if (i >= 0 && i < colors.Length)
                    colors[i] = SKColors.Transparent;
            }
        }
        return _cache = new PointsCache(points, scale, hidden, rects, colors);
    }

    /// <summary>
    /// Картинка-штамп с белым кружком. Все точки рисуются одним вызовом DrawAtlas: штамп повторяется
    /// в каждой точке и окрашивается её цветом. Это в разы быстрее, чем 30 000 отдельных кружков
    /// (замер на 30 000 точек: ≈16 кадров/с кружками против ≈46 кадров/с штампом).
    /// </summary>
    private static class PointSprite
    {
        /// <summary>Сторона штампа в пикселях картинки; рисуется вдвое меньше — так кружок чёткий и на экранах с масштабом 200 %.</summary>
        private const int Size = 16;

        /// <summary>Во сколько раз штамп уменьшается на экране.</summary>
        public const float Scale = 0.5f;

        /// <summary>Видимый диаметр точки на экране, px.</summary>
        public const float Diameter = 5.2f;

        public static readonly SKRect SourceRect = new(0, 0, Size, Size);

        private static SKImage? _image;

        public static SKImage Image => _image ??= Create();

        /// <summary>Рисует картинку-штамп: белый сглаженный кружок на прозрачном фоне.</summary>
        private static SKImage Create()
        {
            using var surface = SKSurface.Create(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul));
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.DrawCircle(Size / 2f, Size / 2f, Diameter / Scale / 2, paint);
            return surface.Snapshot();
        }
    }

    private long _renderedFrames;

    /// <summary>
    /// Сколько раз точки графика действительно нарисованы. Разность за секунду — кадры в секунду самого графика
    /// (замер нагрузки, US-6 и US-7). Рисование идёт в потоке отрисовки, читать можно из любого потока.
    /// </summary>
    public long RenderedFrames => System.Threading.Interlocked.Read(ref _renderedFrames);

    /// <summary>Операция Skia, которая рисует все точки одним вызовом DrawAtlas в потоке отрисовки.</summary>
    private sealed class PointsDrawOperation(Rect bounds, Rect plot, PointsCache cache, AxisMap map, CrossPlot owner)
        : ICustomDrawOperation
    {
        public Rect Bounds => bounds;

        /// <summary>Попадает ли точка экрана в область, которую занимает операция.</summary>
        public bool HitTest(Point p) => bounds.Contains(p);

        /// <summary>Каждый кадр рисуем заново: две операции считаем разными.</summary>
        public bool Equals(ICustomDrawOperation? other) => false;

        /// <summary>Освобождать нечего: кисть создаётся и удаляется внутри Render.</summary>
        public void Dispose() { }

        /// <summary>
        /// Рисует точки: для каждой — сдвиг штампа в её координаты, затем один вызов DrawAtlas с цветами точек.
        /// После отрисовки увеличивает счётчик кадров RenderedFrames.
        /// </summary>
        public void Render(ImmediateDrawingContext context)
        {
            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null)
                return;

            using var lease = leaseFeature.Lease();
            var canvas = lease.SkCanvas;

            // Каждой точке — сдвиг штампа так, чтобы его центр встал в координаты точки.
            var points = cache.Source;
            var half = PointSprite.SourceRect.Width * PointSprite.Scale / 2;
            var transforms = new SKRotationScaleMatrix[points.Count];
            for (var i = 0; i < points.Count; i++)
            {
                var p = points[i];
                // Аргументы: масштаб × cos 0°, масштаб × sin 0° (без поворота), сдвиг по X, сдвиг по Y.
                transforms[i] = new SKRotationScaleMatrix(
                    PointSprite.Scale, 0, (float)map.ToScreenX(p.X) - half, (float)map.ToScreenY(p.Y) - half);
            }

            // Точки на самой границе оси видны целиком: обрезаем по области графика с запасом в радиус точки.
            var r = PointSprite.Diameter / 2;
            canvas.Save();
            canvas.ClipRect(new SKRect((float)plot.Left - r, (float)plot.Top - r, (float)plot.Right + r, (float)plot.Bottom + r));
            using var paint = new SKPaint { IsAntialias = true };
            canvas.DrawAtlas(PointSprite.Image, cache.SpriteRects, transforms, cache.Colors, SKBlendMode.Modulate, paint);
            canvas.Restore();
            System.Threading.Interlocked.Increment(ref owner._renderedFrames);
        }
    }
}
