using CrossPlot.Chart;

namespace CrossPlot.Tests;

/// <summary>
/// Геометрия полигонов (задача T9, история US-4, сценарии 1 и 2, требование Н6).
/// Случаи — из таблицы крайних случаев этапа 2: полигон A = (0;0)(4;0)(4;4)(0;4).
/// </summary>
public class PolygonGeometryTests
{
    private static readonly Vertex[] Square = [new(0, 0), new(4, 0), new(4, 4), new(0, 4)];


    /// <summary>Короткая запись вершины.</summary>
    private static Vertex V(double x, double y) => new(x, y);

    /// <summary>Проверяемый сценарий: Точка на границе считается внутри снаружи нет.</summary>
    [Fact]
    public void Точка_на_границе_считается_внутри_снаружи_нет()
    {
        PlotPoint[] points = [new(2, 2, 40), new(4, 2, 55), new(5, 5, 10)];

        var inside = PolygonGeometry.PointsInside(points, Square);

        Assert.Equal([0, 1], inside);
    }

    /// <summary>Проверяемый сценарий: Граница целиком внутри.</summary>
    [Theory]
    [InlineData(0, 0)]     // вершина
    [InlineData(2, 0)]     // середина нижнего ребра
    [InlineData(0, 3.7)]   // левое ребро
    [InlineData(4, 4)]     // противоположная вершина
    public void Граница_целиком_внутри(double x, double y)
    {
        Assert.True(PolygonGeometry.Contains(Square, x, y));
    }

    /// <summary>Проверяемый сценарий: Граница наклонного ребра с погрешностью вычислений.</summary>
    [Fact]
    public void Граница_наклонного_ребра_с_погрешностью_вычислений()
    {
        Vertex[] triangle = [V(0, 0), V(0.3, 0.1), V(0, 0.7)];
        // 0,1 + 0,2 = 0,30000000000000004 — точка лежит на ребре «на бумаге», а в числах чуть снаружи.
        Assert.True(PolygonGeometry.Contains(triangle, 0.1 + 0.2, 0.1));
    }

    /// <summary>Проверяемый сценарий: Невыпуклый полигон выемка снаружи.</summary>
    [Fact]
    public void Невыпуклый_полигон_выемка_снаружи()
    {
        Vertex[] l = [V(0, 0), V(4, 0), V(4, 1), V(1, 1), V(1, 4), V(0, 4)];

        Assert.True(PolygonGeometry.Contains(l, 0.5, 3));
        Assert.False(PolygonGeometry.Contains(l, 3, 3));
    }

    /// <summary>Проверяемый сценарий: Меньше 3 вершин замкнуть нельзя.</summary>
    [Fact]
    public void Меньше_3_вершин_замкнуть_нельзя()
    {
        Assert.Equal("Нужно не меньше 3 вершин", PolygonGeometry.CheckClose([V(5, 5), V(7, 5)]));
    }

    /// <summary>Проверяемый сценарий: Вершины на одной прямой замкнуть нельзя.</summary>
    [Fact]
    public void Вершины_на_одной_прямой_замкнуть_нельзя()
    {
        Assert.StartsWith("Вершины лежат на одной прямой", PolygonGeometry.CheckClose([V(5, 5), V(6, 6), V(7, 7)]));
    }

    /// <summary>Проверяемый сценарий: Вершина внутри другого полигона вложение.</summary>
    [Fact]
    public void Вершина_внутри_другого_полигона_вложение()
    {
        Assert.Null(PolygonGeometry.CheckNewVertex([], V(2, 2)));
    }

    /// <summary>Проверяемый сценарий: Вершина в углу другого полигона касание.</summary>
    [Fact]
    public void Вершина_в_углу_другого_полигона_касание()
    {
        Assert.Null(PolygonGeometry.CheckNewVertex([V(6, 6)], V(4, 4)));
    }

    /// <summary>Проверяемый сценарий: Ребро сквозь другой полигон пересечение.</summary>
    [Fact]
    public void Ребро_сквозь_другой_полигон_пересечение()
    {
        // Вершины и рёбра проверяются только относительно своего контура.
        Assert.Null(PolygonGeometry.CheckNewVertex([V(5, 1)], V(3, 3)));

        Assert.Null(PolygonGeometry.CheckNewVertex([V(5, 1)], V(-1, 3)));
    }

    /// <summary>Проверяемый сценарий: Ребро вдоль стороны другого полигона касание.</summary>
    [Fact]
    public void Ребро_вдоль_стороны_другого_полигона_касание()
    {
        Assert.Null(PolygonGeometry.CheckNewVertex([V(4, -2)], V(4, 6)));
    }

    /// <summary>Проверяемый сценарий: Самопересечение четвёртая вершина не принята.</summary>
    [Fact]
    public void Самопересечение_четвёртая_вершина_не_принята()
    {
        Vertex[] draft = [V(5, 0), V(7, 2), V(7, 0)];

        Assert.Equal("Ребро пересекает сам рисуемый полигон", PolygonGeometry.CheckNewVertex(draft, V(5, 2)));
    }

    /// <summary>Проверяемый сценарий: Ребро назад по той же прямой не принято.</summary>
    [Fact]
    public void Ребро_назад_по_той_же_прямой_не_принято()
    {
        Assert.NotNull(PolygonGeometry.CheckNewVertex([V(5, 5), V(8, 5)], V(6, 5)));
    }

    /// <summary>Проверяемый сценарий: Повтор вершины не принят.</summary>
    [Fact]
    public void Повтор_вершины_не_принят()
    {
        Assert.Equal("Вершина совпадает с уже поставленной", PolygonGeometry.CheckNewVertex([V(5, 5), V(8, 5)], V(5, 5)));
    }

    /// <summary>Проверяемый сценарий: Нормальный полигон рядом с A принимается и замыкается.</summary>
    [Fact]
    public void Нормальный_полигон_рядом_с_A_принимается_и_замыкается()
    {
        var draft = new List<Vertex>();
        foreach (var v in new[] { V(5, 0), V(8, 0), V(8, 3), V(5, 3) })
        {
            Assert.Null(PolygonGeometry.CheckNewVertex(draft, v));
            draft.Add(v);
        }

        Assert.Null(PolygonGeometry.CheckClose(draft));
    }

    /// <summary>Проверяемый сценарий: Новый полигон вокруг A вложение при замыкании.</summary>
    [Fact]
    public void Новый_полигон_вокруг_A_вложение_при_замыкании()
    {
        Vertex[] around = [V(-1, -1), V(6, -1), V(6, 6), V(-1, 6)];

        Assert.Null(PolygonGeometry.CheckClose(around));
    }

    /// <summary>Проверяемый сценарий: Замыкающее ребро пересекает свой полигон.</summary>
    [Fact]
    public void Замыкающее_ребро_пересекает_свой_полигон()
    {
        // «Бантик» (5;0)(8;3)(8;0)(5;3): самопересечение ловится уже на четвёртой вершине.
        Vertex[] bow = [V(5, 0), V(8, 3), V(8, 0), V(5, 3)];
        Assert.NotNull(PolygonGeometry.CheckNewVertex(bow[..3], bow[3]));

        // «Бантик» (5;0)(8;0)(5;3)(8;3): все вершины принимаются, а пересекает своё первое ребро только замыкание (8;3) → (5;0).
        Assert.Equal("Замыкающее ребро пересекает сам полигон", PolygonGeometry.CheckClose([V(5, 0), V(8, 0), V(5, 3), V(8, 3)]));
    }

    /// <summary>Проверяемый сценарий: Замыкающее ребро касается другого полигона.</summary>
    [Fact]
    public void Замыкающее_ребро_касается_другого_полигона()
    {
        Vertex[] draft = [V(4, 6), V(6, 6), V(6, -2), V(4, -2)];

        Assert.Null(PolygonGeometry.CheckClose(draft));
    }
}
