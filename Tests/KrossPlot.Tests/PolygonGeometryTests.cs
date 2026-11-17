using Avalonia.Media;
using KrossPlot.Chart;

namespace KrossPlot.Tests;

/// <summary>
/// Геометрия полигонов (задача T9, история US-4, сценарии 1 и 2, требование Н6).
/// Случаи — из таблицы крайних случаев этапа 2: полигон A = (0;0)(4;0)(4;4)(0;4).
/// </summary>
public class PolygonGeometryTests
{
    private static readonly Vertex[] Square = [new(0, 0), new(4, 0), new(4, 4), new(0, 4)];

    private static readonly PlotPolygon A = new("A", Square, Colors.Orange);

    /// <summary>Короткая запись вершины.</summary>
    private static Vertex V(double x, double y) => new(x, y);

    [Fact]
    public void Точка_на_границе_считается_внутри_снаружи_нет()
    {
        PlotPoint[] points = [new(2, 2, 40), new(4, 2, 55), new(5, 5, 10)];

        var inside = PolygonGeometry.PointsInside(points, Square);

        Assert.Equal([0, 1], inside);
    }

    [Theory]
    [InlineData(0, 0)]     // вершина
    [InlineData(2, 0)]     // середина нижнего ребра
    [InlineData(0, 3.7)]   // левое ребро
    [InlineData(4, 4)]     // противоположная вершина
    public void Граница_целиком_внутри(double x, double y)
    {
        Assert.True(PolygonGeometry.Contains(Square, x, y));
    }

    [Fact]
    public void Граница_наклонного_ребра_с_погрешностью_вычислений()
    {
        Vertex[] triangle = [V(0, 0), V(0.3, 0.1), V(0, 0.7)];
        // 0,1 + 0,2 = 0,30000000000000004 — точка лежит на ребре «на бумаге», а в числах чуть снаружи.
        Assert.True(PolygonGeometry.Contains(triangle, 0.1 + 0.2, 0.1));
    }

    [Fact]
    public void Невыпуклый_полигон_выемка_снаружи()
    {
        Vertex[] l = [V(0, 0), V(4, 0), V(4, 1), V(1, 1), V(1, 4), V(0, 4)];

        Assert.True(PolygonGeometry.Contains(l, 0.5, 3));
        Assert.False(PolygonGeometry.Contains(l, 3, 3));
    }

    [Fact]
    public void Меньше_3_вершин_замкнуть_нельзя()
    {
        Assert.Equal("Нужно не меньше 3 вершин", PolygonGeometry.CheckClose([V(5, 5), V(7, 5)], [A]));
    }

    [Fact]
    public void Вершины_на_одной_прямой_замкнуть_нельзя()
    {
        Assert.StartsWith("Вершины лежат на одной прямой", PolygonGeometry.CheckClose([V(5, 5), V(6, 6), V(7, 7)], []));
    }

    [Fact]
    public void Вершина_внутри_другого_полигона_вложение()
    {
        Assert.Equal("Вершина внутри полигона A", PolygonGeometry.CheckNewVertex([], V(2, 2), [A]));
    }

    [Fact]
    public void Вершина_в_углу_другого_полигона_касание()
    {
        Assert.Equal("Вершина касается полигона A", PolygonGeometry.CheckNewVertex([V(6, 6)], V(4, 4), [A]));
    }

    [Fact]
    public void Ребро_сквозь_другой_полигон_пересечение()
    {
        // Ребро (5;1) → (3;3): вершина (3;3) внутри A, поэтому сначала срабатывает вложение…
        Assert.Equal("Вершина внутри полигона A", PolygonGeometry.CheckNewVertex([V(5, 1)], V(3, 3), [A]));
        // …а ребро, которое проходит A насквозь, не заходя вершиной внутрь, — пересечение.
        Assert.Equal("Ребро пересекает полигон A", PolygonGeometry.CheckNewVertex([V(5, 1)], V(-1, 3), [A]));
    }

    [Fact]
    public void Ребро_вдоль_стороны_другого_полигона_касание()
    {
        Assert.Equal("Ребро касается полигона A", PolygonGeometry.CheckNewVertex([V(4, -2)], V(4, 6), [A]));
    }

    [Fact]
    public void Самопересечение_четвёртая_вершина_не_принята()
    {
        Vertex[] draft = [V(5, 0), V(7, 2), V(7, 0)];

        Assert.Equal("Ребро пересекает сам рисуемый полигон", PolygonGeometry.CheckNewVertex(draft, V(5, 2), [A]));
    }

    [Fact]
    public void Ребро_назад_по_той_же_прямой_не_принято()
    {
        Assert.NotNull(PolygonGeometry.CheckNewVertex([V(5, 5), V(8, 5)], V(6, 5), []));
    }

    [Fact]
    public void Повтор_вершины_не_принят()
    {
        Assert.Equal("Вершина совпадает с уже поставленной", PolygonGeometry.CheckNewVertex([V(5, 5), V(8, 5)], V(5, 5), []));
    }

    [Fact]
    public void Нормальный_полигон_рядом_с_A_принимается_и_замыкается()
    {
        var draft = new List<Vertex>();
        foreach (var v in new[] { V(5, 0), V(8, 0), V(8, 3), V(5, 3) })
        {
            Assert.Null(PolygonGeometry.CheckNewVertex(draft, v, [A]));
            draft.Add(v);
        }

        Assert.Null(PolygonGeometry.CheckClose(draft, [A]));
    }

    [Fact]
    public void Новый_полигон_вокруг_A_вложение_при_замыкании()
    {
        Vertex[] around = [V(-1, -1), V(6, -1), V(6, 6), V(-1, 6)];

        Assert.Equal("Полигон A оказался бы внутри нового", PolygonGeometry.CheckClose(around, [A]));
    }

    [Fact]
    public void Замыкающее_ребро_пересекает_свой_полигон()
    {
        // «Бантик» (5;0)(8;3)(8;0)(5;3): самопересечение ловится уже на четвёртой вершине.
        Vertex[] bow = [V(5, 0), V(8, 3), V(8, 0), V(5, 3)];
        Assert.NotNull(PolygonGeometry.CheckNewVertex(bow[..3], bow[3], []));

        // «Бантик» (5;0)(8;0)(5;3)(8;3): все вершины принимаются, а пересекает своё первое ребро только замыкание (8;3) → (5;0).
        Assert.Equal("Замыкающее ребро пересекает сам полигон", PolygonGeometry.CheckClose([V(5, 0), V(8, 0), V(5, 3), V(8, 3)], []));
    }

    [Fact]
    public void Замыкающее_ребро_касается_другого_полигона()
    {
        Vertex[] draft = [V(4, 6), V(6, 6), V(6, -2), V(4, -2)];

        Assert.Equal("Ребро касается полигона A", PolygonGeometry.CheckClose(draft, [A]));
    }
}
