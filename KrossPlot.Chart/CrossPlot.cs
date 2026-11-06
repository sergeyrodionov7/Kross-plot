using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace KrossPlot.Chart;

/// <summary>
/// Контрол кросс-плота. Рисует все точки за один проход через SkiaSharp.
/// Версия скелета (T1): один цвет, осей нет, диапазоны берутся по данным.
/// </summary>
public class CrossPlot : Control
{
    public static readonly StyledProperty<IReadOnlyList<PlotPoint>?> PointsProperty =
        AvaloniaProperty.Register<CrossPlot, IReadOnlyList<PlotPoint>?>(nameof(Points));

    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<CrossPlot, IBrush?>(nameof(Background), Brushes.White);

    static CrossPlot()
    {
        AffectsRender<CrossPlot>(PointsProperty, BackgroundProperty);
    }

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

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (Background is { } background)
            context.FillRectangle(background, bounds);

        if (Points is not { Count: > 0 } points)
            return;

        var view = DataRange.FromPoints(points);
        context.Custom(new PointsDrawOperation(bounds, points, view));
    }

    /// <summary>Видимая область данных; по краям добавлено 5 %, чтобы крайние точки не обрезались.</summary>
    internal readonly record struct DataRange(double MinX, double MaxX, double MinY, double MaxY)
    {
        public static DataRange FromPoints(IReadOnlyList<PlotPoint> points)
        {
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            for (var i = 0; i < points.Count; i++)
            {
                var p = points[i];
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
            }
            (minX, maxX) = Pad(minX, maxX);
            (minY, maxY) = Pad(minY, maxY);
            return new DataRange(minX, maxX, minY, maxY);
        }

        private static (double, double) Pad(double min, double max)
        {
            var span = max - min;
            if (span <= 0) return (min - 0.5, max + 0.5);
            return (min - span * 0.05, max + span * 0.05);
        }
    }

    private sealed class PointsDrawOperation(Rect bounds, IReadOnlyList<PlotPoint> points, DataRange view) : ICustomDrawOperation
    {
        private const float PointSize = 5f;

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

            var sx = bounds.Width / (view.MaxX - view.MinX);
            var sy = bounds.Height / (view.MaxY - view.MinY);
            var buffer = new SKPoint[points.Count];
            for (var i = 0; i < points.Count; i++)
            {
                var p = points[i];
                buffer[i] = new SKPoint(
                    (float)((p.X - view.MinX) * sx),
                    (float)(bounds.Height - (p.Y - view.MinY) * sy));
            }

            using var paint = new SKPaint
            {
                Color = new SKColor(0x1F, 0x5F, 0xA8),
                StrokeWidth = PointSize,
                StrokeCap = SKStrokeCap.Round,
                IsAntialias = true,
            };
            canvas.Save();
            canvas.ClipRect(new SKRect(0, 0, (float)bounds.Width, (float)bounds.Height));
            canvas.DrawPoints(SKPointMode.Points, buffer, paint);
            canvas.Restore();
        }
    }
}
