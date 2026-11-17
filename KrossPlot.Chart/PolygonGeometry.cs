using System;
using System.Collections.Generic;

namespace KrossPlot.Chart;

/// <summary>
/// Геометрия полигонов (T9, US-4, сценарии 1 и 2, требование Н6). Только чистые функции, без интерфейса.
/// Правила задачи: точка на границе полигона считается внутри; полигоны не пересекаются, не касаются
/// и не вкладываются друг в друга; полигон без самопересечений и не меньше чем из 3 вершин.
/// Проверки возвращают текст причины для пользователя или null, если всё в порядке.
/// </summary>
public static class PolygonGeometry
{
    /// <summary>Минимальное число вершин замкнутого полигона.</summary>
    public const int MinVertices = 3;

    /// <summary>Как связаны два отрезка.</summary>
    public enum SegmentRelation
    {
        /// <summary>Общих точек нет.</summary>
        Apart,

        /// <summary>Общая точка есть, но отрезки не проходят друг сквозь друга: конец на другом отрезке или наложение на одной прямой.</summary>
        Touch,

        /// <summary>Отрезки пересекаются «крест-накрест» во внутренней точке обоих.</summary>
        Cross,
    }

    /// <summary>Лежит ли точка внутри полигона или на его границе.</summary>
    public static bool Contains(IReadOnlyList<Vertex> polygon, double x, double y)
    {
        var p = new Vertex(x, y);
        return OnBoundary(polygon, p) || StrictlyInside(polygon, p);
    }

    /// <summary>Номера точек (по порядку в списке), которые лежат внутри полигона или на его границе.</summary>
    public static List<int> PointsInside(IReadOnlyList<PlotPoint> points, IReadOnlyList<Vertex> polygon)
    {
        // Сначала дешёвая проверка по описанному прямоугольнику — она отсекает почти все точки.
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        foreach (var v in polygon)
        {
            minX = Math.Min(minX, v.X); maxX = Math.Max(maxX, v.X);
            minY = Math.Min(minY, v.Y); maxY = Math.Max(maxY, v.Y);
        }
        var inside = new List<int>();
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            if (p.X >= minX && p.X <= maxX && p.Y >= minY && p.Y <= maxY && Contains(polygon, p.X, p.Y))
                inside.Add(i);
        }
        return inside;
    }

    /// <summary>
    /// Можно ли добавить вершину <paramref name="next"/> к недорисованному полигону <paramref name="draft"/>.
    /// Новая вершина и новое ребро (от последней вершины к новой) не должны трогать готовые полигоны
    /// и уже нарисованные рёбра этого же полигона.
    /// </summary>
    public static string? CheckNewVertex(IReadOnlyList<Vertex> draft, Vertex next, IReadOnlyList<PlotPolygon> others)
    {
        foreach (var other in others)
        {
            if (OnBoundary(other.Vertices, next))
                return $"Вершина касается полигона {other.Name}";
            if (StrictlyInside(other.Vertices, next))
                return $"Вершина внутри полигона {other.Name}";
        }

        foreach (var v in draft)
        {
            if (Same(v, next))
                return "Вершина совпадает с уже поставленной";
        }

        if (draft.Count == 0)
            return null;

        var last = draft[^1];
        if (EdgeAgainstOthers(last, next, others) is { } reason)
            return reason;

        // Свои рёбра: все, кроме последнего (оно сходится с новым в вершине last — это законно, если не идёт назад по той же прямой).
        for (var i = 0; i + 1 < draft.Count; i++)
        {
            var a = draft[i];
            var b = draft[i + 1];
            var relation = Relate(a, b, last, next);
            var adjacent = i + 1 == draft.Count - 1;
            if (adjacent ? OverlapsBeyondSharedPoint(a, b, last, next) : relation != SegmentRelation.Apart)
                return "Ребро пересекает сам рисуемый полигон";
        }
        return null;
    }

    /// <summary>
    /// Можно ли замкнуть полигон: хватает вершин, у него есть площадь, замыкающее ребро (последняя → первая вершина)
    /// никого не задевает и внутри нового полигона не оказался готовый полигон.
    /// </summary>
    public static string? CheckClose(IReadOnlyList<Vertex> draft, IReadOnlyList<PlotPolygon> others)
    {
        if (draft.Count < MinVertices)
            return $"Нужно не меньше {MinVertices} вершин";
        if (AllOnOneLine(draft))
            return "Вершины лежат на одной прямой — у полигона нет площади";

        var first = draft[0];
        var last = draft[^1];
        if (EdgeAgainstOthers(last, first, others) is { } reason)
            return reason;

        // Замыкающее ребро сходится в вершинах с первым и последним рёбрами — их проверяем только на наложение.
        for (var i = 0; i + 1 < draft.Count; i++)
        {
            var a = draft[i];
            var b = draft[i + 1];
            var touchesFirst = i == 0;
            var touchesLast = i + 1 == draft.Count - 1;
            var bad = touchesFirst || touchesLast
                ? OverlapsBeyondSharedPoint(a, b, last, first)
                : Relate(a, b, last, first) != SegmentRelation.Apart;
            if (bad)
                return "Замыкающее ребро пересекает сам полигон";
        }

        foreach (var other in others)
        {
            if (StrictlyInside(draft, other.Vertices[0]))
                return $"Полигон {other.Name} оказался бы внутри нового";
        }
        return null;
    }

    /// <summary>Как связаны отрезки a1–a2 и b1–b2.</summary>
    public static SegmentRelation Relate(Vertex a1, Vertex a2, Vertex b1, Vertex b2)
    {
        var eps = Math.Max(Epsilon(a1, a2), Epsilon(b1, b2));
        var d1 = Side(b1, b2, a1, eps);
        var d2 = Side(b1, b2, a2, eps);
        var d3 = Side(a1, a2, b1, eps);
        var d4 = Side(a1, a2, b2, eps);

        if (d1 * d2 < 0 && d3 * d4 < 0)
            return SegmentRelation.Cross;
        if ((d1 == 0 && OnSegment(b1, b2, a1, eps)) || (d2 == 0 && OnSegment(b1, b2, a2, eps)) ||
            (d3 == 0 && OnSegment(a1, a2, b1, eps)) || (d4 == 0 && OnSegment(a1, a2, b2, eps)))
            return SegmentRelation.Touch;
        return SegmentRelation.Apart;
    }

    /// <summary>Проверяет новое ребро против рёбер готовых полигонов: null — не задевает, иначе причина («пересекает» или «касается»).</summary>
    private static string? EdgeAgainstOthers(Vertex from, Vertex to, IReadOnlyList<PlotPolygon> others)
    {
        foreach (var other in others)
        {
            var vs = other.Vertices;
            for (var i = 0; i < vs.Count; i++)
            {
                switch (Relate(from, to, vs[i], vs[(i + 1) % vs.Count]))
                {
                    case SegmentRelation.Cross:
                        return $"Ребро пересекает полигон {other.Name}";
                    case SegmentRelation.Touch:
                        return $"Ребро касается полигона {other.Name}";
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Соседние рёбра a–b и b–c (общая вершина b — конец <paramref name="a2"/> и начало <paramref name="b1"/>) законно касаются в b.
    /// Плохо, только если новое ребро идёт назад вдоль старого: они на одной прямой и накладываются дальше точки b.
    /// </summary>
    private static bool OverlapsBeyondSharedPoint(Vertex a1, Vertex a2, Vertex b1, Vertex b2)
    {
        var eps = Math.Max(Epsilon(a1, a2), Epsilon(b1, b2));
        if (Side(a1, a2, b1, eps) != 0 || Side(a1, a2, b2, eps) != 0)
            return false; // не на одной прямой
        // На одной прямой: проверяем, лежит ли дальний конец одного отрезка внутри другого (не в общей вершине).
        foreach (var (p, seg1, seg2) in new[] { (b1, a1, a2), (b2, a1, a2), (a1, b1, b2), (a2, b1, b2) })
        {
            if (OnSegment(seg1, seg2, p, eps) && !Same(p, seg1, eps) && !Same(p, seg2, eps))
                return true;
        }
        return false;
    }

    /// <summary>Лежит ли точка на границе полигона (на одном из рёбер, с допуском).</summary>
    private static bool OnBoundary(IReadOnlyList<Vertex> polygon, Vertex p)
    {
        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            var eps = Epsilon(a, b);
            if (Side(a, b, p, eps) == 0 && OnSegment(a, b, p, eps))
                return true;
        }
        return false;
    }

    /// <summary>Строго внутри (по правилу «чётно-нечётно»: луч вправо пересекает границу нечётное число раз).</summary>
    private static bool StrictlyInside(IReadOnlyList<Vertex> polygon, Vertex p)
    {
        if (OnBoundary(polygon, p))
            return false;
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var a = polygon[i];
            var b = polygon[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>С какой стороны от прямой a–b лежит p: −1, 0 (на прямой с допуском) или +1.</summary>
    private static int Side(Vertex a, Vertex b, Vertex p, double eps)
    {
        var cross = (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
        var length = Math.Max(Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)), eps);
        // cross / length — расстояние от p до прямой.
        return Math.Abs(cross / length) <= eps ? 0 : Math.Sign(cross);
    }

    /// <summary>Лежит ли p (уже известно, что на прямой a–b) в пределах отрезка a–b.</summary>
    private static bool OnSegment(Vertex a, Vertex b, Vertex p, double eps) =>
        p.X >= Math.Min(a.X, b.X) - eps && p.X <= Math.Max(a.X, b.X) + eps &&
        p.Y >= Math.Min(a.Y, b.Y) - eps && p.Y <= Math.Max(a.Y, b.Y) + eps;

    /// <summary>Совпадают ли две вершины с учётом допуска по их масштабу.</summary>
    private static bool Same(Vertex a, Vertex b) => Same(a, b, Epsilon(a, b));

    /// <summary>Совпадают ли две вершины с заданным допуском.</summary>
    private static bool Same(Vertex a, Vertex b, double eps) => Math.Abs(a.X - b.X) <= eps && Math.Abs(a.Y - b.Y) <= eps;

    /// <summary>
    /// Допуск сравнения: миллиардная доля масштаба координат. Без него точка «ровно на границе»
    /// из-за погрешности чисел с плавающей точкой иногда оказывалась бы снаружи.
    /// </summary>
    private static double Epsilon(params ReadOnlySpan<Vertex> vertices)
    {
        var scale = 1.0;
        foreach (var v in vertices)
            scale = Math.Max(scale, Math.Max(Math.Abs(v.X), Math.Abs(v.Y)));
        return scale * 1e-9;
    }

    /// <summary>Допуск сравнения для списка вершин — то же, что для отдельных вершин.</summary>
    private static double Epsilon(IReadOnlyList<Vertex> vertices)
    {
        var scale = 1.0;
        foreach (var v in vertices)
            scale = Math.Max(scale, Math.Max(Math.Abs(v.X), Math.Abs(v.Y)));
        return scale * 1e-9;
    }

    /// <summary>
    /// Лежат ли все вершины на одной прямой. Площадь со знаком для этого не годится:
    /// у «бантика» с самопересечением она тоже бывает нулевой.
    /// </summary>
    private static bool AllOnOneLine(IReadOnlyList<Vertex> polygon)
    {
        var eps = Epsilon(polygon);
        var a = polygon[0];
        var b = polygon[1];
        foreach (var p in polygon)
        {
            if (Side(a, b, p, eps) != 0)
                return false;
        }
        return true;
    }
}
