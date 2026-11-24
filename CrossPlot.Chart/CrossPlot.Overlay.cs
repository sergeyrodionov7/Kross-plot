using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace CrossPlot.Chart;

/// <summary>
/// Всё, что должно лежать поверх точек: полигоны с именами, недорисованный полигон и рамка зума.
/// Точки рисуются операцией Skia, а она выполняется после обычных команд рисования контрола — всё нарисованное
/// обычным способом оказывалось под точками. Поэтому этот слой — тоже операция Skia, вторая после точек:
/// такие операции выполняются строго по порядку.
/// </summary>
public partial class CrossPlot
{
    /// <summary>Полигон, уже пересчитанный в пиксели экрана.</summary>
    private sealed record ScreenPolygon(SKPoint[] Points, SKColor Color, string Name, SKPoint Center);

    /// <summary>Снимок того, что рисует слой, — собирается в Render и дальше не меняется.</summary>
    private sealed record OverlayScene(
        Rect Plot,
        ScreenPolygon[] Polygons,
        SKPoint[] Draft,
        SKPoint? Hover,
        SKColor DraftColor,
        Rect? ZoomRect,
        float FontSize);

    /// <summary>Перерисовать график вместе со слоем поверх точек.</summary>
    private void Redraw() => InvalidateVisual();

    /// <summary>Собирает снимок слоя поверх точек: полигоны, черновик и рамку зума, уже пересчитанные в пиксели экрана.</summary>
    private OverlayScene BuildOverlay(AxisMap map)
    {
        // Переводит вершину из координат данных в пиксели слоя Skia по текущему отображению осей.
        SKPoint ToSk(Vertex v) => new((float)map.ToScreenX(v.X), (float)map.ToScreenY(v.Y));

        var polygons = Polygons.Select(p =>
        {
            var points = p.Vertices.Select(ToSk).ToArray();
            var center = new SKPoint(points.Average(q => q.X), points.Average(q => q.Y));
            return new ScreenPolygon(points, new SKColor(p.Color.R, p.Color.G, p.Color.B), p.Name, center);
        }).ToArray();

        SKPoint? hover = _hover is { } h ? new SKPoint((float)h.X, (float)h.Y) : null;
        Rect? zoom = _zoomStart is { } start ? new Rect(start, _zoomEnd).Normalize() : null;
        var c = PolygonColor;
        return new OverlayScene(map.Plot, polygons, _draft.Select(ToSk).ToArray(), hover,
            new SKColor(c.R, c.G, c.B), zoom, (float)FontSize + 2);
    }

    /// <summary>Операция Skia, которая рисует слой поверх точек. Выполняется в потоке отрисовки по готовому снимку.</summary>
    private sealed class OverlayDrawOperation(Rect bounds, OverlayScene scene) : ICustomDrawOperation
    {
        private static readonly SKColor ZoomColor = new(0x1F, 0x5F, 0xA8);

        public Rect Bounds => bounds;

        /// <summary>Слой мышь не ловит: щелчки достаются самому графику.</summary>
        public bool HitTest(Point p) => false;

        /// <summary>Каждый кадр рисуем заново: два снимка слоя считаем разными.</summary>
        public bool Equals(ICustomDrawOperation? other) => false;

        /// <summary>Освобождать нечего: кисти и шрифты создаются и удаляются внутри Render.</summary>
        public void Dispose() { }

        /// <summary>Рисует слой: полигоны с заливкой и именами, недорисованный полигон и пунктирную рамку зума. Всё обрезается по области графика.</summary>
        public void Render(ImmediateDrawingContext context)
        {
            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null)
                return;
            using var lease = leaseFeature.Lease();
            var canvas = lease.SkCanvas;

            canvas.Save();
            var plot = scene.Plot;
            canvas.ClipRect(new SKRect((float)plot.Left, (float)plot.Top, (float)plot.Right, (float)plot.Bottom));

            foreach (var polygon in scene.Polygons)
            {
                // Шрифт подбираем под имя: на Linux системный шрифт бывает без кириллицы.
                using var font = new SKFont(NameTypeface.For(polygon.Name), scene.FontSize);
                using var path = new SKPath();
                path.AddPoly(polygon.Points, close: true);
                using var fill = new SKPaint { Color = polygon.Color.WithAlpha(PolygonFillAlpha), IsAntialias = true };
                using var stroke = new SKPaint { Color = polygon.Color, Style = SKPaintStyle.Stroke, StrokeWidth = 2, IsAntialias = true };
                canvas.DrawPath(path, fill);
                canvas.DrawPath(path, stroke);
                DrawName(canvas, font, polygon);
            }

            DrawDraft(canvas, scene);

            if (scene.ZoomRect is { } zoom)
            {
                var rect = new SKRect((float)zoom.Left, (float)zoom.Top, (float)zoom.Right, (float)zoom.Bottom);
                using var fill = new SKPaint { Color = ZoomColor.WithAlpha(0x30) };
                using var dash = SKPathEffect.CreateDash([5, 4], 0);
                using var stroke = new SKPaint { Color = ZoomColor, Style = SKPaintStyle.Stroke, StrokeWidth = 1, PathEffect = dash };
                canvas.DrawRect(rect, fill);
                canvas.DrawRect(rect, stroke);
            }
            canvas.Restore();
        }

        /// <summary>Имя полигона в его середине, с белой обводкой — чтобы читалось поверх пёстрых точек.</summary>
        private static void DrawName(SKCanvas canvas, SKFont font, ScreenPolygon polygon)
        {
            var baseline = polygon.Center.Y + font.Size / 3;
            using var halo = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 3, IsAntialias = true };
            using var text = new SKPaint { Color = polygon.Color, IsAntialias = true };
            canvas.DrawText(polygon.Name, polygon.Center.X, baseline, SKTextAlign.Center, font, halo);
            canvas.DrawText(polygon.Name, polygon.Center.X, baseline, SKTextAlign.Center, font, text);
        }

        /// <summary>Недорисованный полигон: рёбра, пунктир от последней вершины к мыши, кружки вершин.</summary>
        private static void DrawDraft(SKCanvas canvas, OverlayScene scene)
        {
            var draft = scene.Draft;
            if (draft.Length == 0)
                return;
            using var line = new SKPaint { Color = scene.DraftColor, Style = SKPaintStyle.Stroke, StrokeWidth = 2, IsAntialias = true };
            for (var i = 0; i + 1 < draft.Length; i++)
                canvas.DrawLine(draft[i], draft[i + 1], line);
            if (scene.Hover is { } hover)
            {
                using var dash = SKPathEffect.CreateDash([5, 4], 0);
                using var rubber = new SKPaint { Color = scene.DraftColor, Style = SKPaintStyle.Stroke, StrokeWidth = 1, PathEffect = dash, IsAntialias = true };
                canvas.DrawLine(draft[^1], hover, rubber);
            }
            using var dot = new SKPaint { Color = SKColors.White, IsAntialias = true };
            foreach (var v in draft)
            {
                canvas.DrawCircle(v, 3.5f, dot);
                canvas.DrawCircle(v, 3.5f, line);
            }
        }
    }
}
