using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace KrossPlot.Chart;

/// <summary>
/// Контрол кросс-плота. Рисует оси с делениями 1·2·5×10ⁿ, сетку, подписи
/// и все точки за один проход через SkiaSharp.
/// Пока (T3): точки одного цвета, диапазоны осей подбираются по данным.
/// </summary>
public class CrossPlot : Control
{
    public static readonly StyledProperty<IReadOnlyList<PlotPoint>?> PointsProperty =
        AvaloniaProperty.Register<CrossPlot, IReadOnlyList<PlotPoint>?>(nameof(Points));

    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<CrossPlot, IBrush?>(nameof(Background), Brushes.White);

    public static readonly StyledProperty<IBrush> ForegroundProperty =
        AvaloniaProperty.Register<CrossPlot, IBrush>(nameof(Foreground), new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)));

    public static readonly StyledProperty<double> FontSizeProperty =
        AvaloniaProperty.Register<CrossPlot, double>(nameof(FontSize), 12);

    /// <summary>Длина чёрточки деления, px.</summary>
    private const double TickLength = 5;

    /// <summary>Зазор между чёрточкой и подписью, px.</summary>
    private const double LabelGap = 4;

    /// <summary>Поле вокруг всего графика, px.</summary>
    private const double Padding = 10;

    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xE6)), 1);

    static CrossPlot()
    {
        AffectsRender<CrossPlot>(PointsProperty, BackgroundProperty, ForegroundProperty, FontSizeProperty);
    }

    /// <summary>Точки графика. null или пустой список — пустой график с осями 0…1.</summary>
    public IReadOnlyList<PlotPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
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

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (Background is { } background)
            context.FillRectangle(background, bounds);

        var points = Points ?? [];
        var (xAxis, yAxis) = AxesFor(points);
        var xLabels = Labels(xAxis);
        var yLabels = Labels(yAxis);

        var plot = PlotArea(bounds, xLabels, yLabels);
        if (plot.Width < 20 || plot.Height < 20)
            return;

        var map = new AxisMap(plot, xAxis, yAxis);
        DrawGridAndTicks(context, plot, map, xAxis, yAxis, xLabels, yLabels);

        if (points.Count > 0)
            context.Custom(new PointsDrawOperation(bounds, plot, CacheFor(points), map));
    }

    /// <summary>Деления по данным; без данных — оси 0…1.</summary>
    internal static (NiceAxis X, NiceAxis Y) AxesFor(IReadOnlyList<PlotPoint> points)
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

    private (double Value, FormattedText Text)[] Labels(NiceAxis axis)
    {
        var ticks = axis.Ticks();
        var format = "F" + axis.Decimals;
        var typeface = new Typeface(FontFamily.Default);
        var labels = new (double, FormattedText)[ticks.Count];
        for (var i = 0; i < ticks.Count; i++)
        {
            var text = ticks[i].ToString(format, CultureInfo.CurrentCulture);
            labels[i] = (ticks[i], new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, FontSize, Foreground));
        }
        return labels;
    }

    /// <summary>Прямоугольник под точки: слева место под подписи Y, снизу — под подписи X и названия осей.</summary>
    private Rect PlotArea(Rect bounds, (double, FormattedText Text)[] xLabels, (double, FormattedText Text)[] yLabels)
    {
        double yLabelWidth = 0, labelHeight = 0;
        foreach (var (_, text) in yLabels)
        {
            yLabelWidth = Math.Max(yLabelWidth, text.Width);
            labelHeight = Math.Max(labelHeight, text.Height);
        }
        var lastXLabelHalf = xLabels.Length > 0 ? xLabels[^1].Text.Width / 2 : 0;

        var left = Padding + yLabelWidth + LabelGap + TickLength;
        var top = Padding + labelHeight * 1.5;          // сверху — название оси Y
        var right = Padding + Math.Max(lastXLabelHalf, labelHeight); // справа — название оси X
        var bottom = Padding + labelHeight + LabelGap + TickLength;
        return new Rect(left, top, Math.Max(0, bounds.Width - left - right), Math.Max(0, bounds.Height - top - bottom));
    }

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

        // Названия осей: «Y» над левым верхним углом, «X» справа от правого нижнего.
        var typeface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var titleY = new FormattedText("Y", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, FontSize, Foreground);
        var titleX = new FormattedText("X", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, FontSize, Foreground);
        context.DrawText(titleY, new Point(plot.Left - titleY.Width / 2, plot.Top - titleY.Height - LabelGap));
        context.DrawText(titleX, new Point(plot.Right + LabelGap, plot.Bottom - titleX.Height / 2));
    }

    /// <summary>Пересчёт координат данных в пиксели области графика (ось Y направлена вверх).</summary>
    internal readonly record struct AxisMap(Rect Plot, NiceAxis X, NiceAxis Y)
    {
        public double ToScreenX(double x) => Plot.Left + (x - X.Min) / (X.Max - X.Min) * Plot.Width;

        public double ToScreenY(double y) => Plot.Bottom - (y - Y.Min) / (Y.Max - Y.Min) * Plot.Height;
    }

    /// <summary>
    /// Неизменные между кадрами данные отрисовки: для каждой точки — какой кусок картинки-штампа брать и каким цветом.
    /// Пересоздаются, только когда меняется сам список точек.
    /// </summary>
    private sealed class PointsCache(IReadOnlyList<PlotPoint> source, SKRect[] spriteRects, SKColor[] colors)
    {
        public IReadOnlyList<PlotPoint> Source { get; } = source;
        public SKRect[] SpriteRects { get; } = spriteRects;
        public SKColor[] Colors { get; } = colors;
    }

    private PointsCache? _cache;

    private PointsCache CacheFor(IReadOnlyList<PlotPoint> points)
    {
        if (_cache is { } cache && ReferenceEquals(cache.Source, points))
            return cache;

        var rects = new SKRect[points.Count];
        var colors = new SKColor[points.Count];
        Array.Fill(rects, PointSprite.SourceRect);
        Array.Fill(colors, new SKColor(0x1F, 0x5F, 0xA8));
        return _cache = new PointsCache(points, rects, colors);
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

        private static SKImage Create()
        {
            using var surface = SKSurface.Create(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul));
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.DrawCircle(Size / 2f, Size / 2f, Diameter / Scale / 2, paint);
            return surface.Snapshot();
        }
    }

    private sealed class PointsDrawOperation(Rect bounds, Rect plot, PointsCache cache, AxisMap map) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;

        public bool HitTest(Point p) => bounds.Contains(p);

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Dispose() { }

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
        }
    }
}
