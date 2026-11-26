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

    [Fact]
    public void Точка_на_границе_считается_внутри_снаружи_нет()
    {
        // Arrange
        PlotPoint[] points = [new(2, 2, 40), new(4, 2, 55), new(5, 5, 10)];

        // Act
        var inside = PolygonGeometry.PointsInside(points, Square);

        // Assert
        Assert.Equal([0, 1], inside);
    }

    [Theory]
    [InlineData(0, 0)]     // вершина
    [InlineData(2, 0)]     // середина нижнего ребра
    [InlineData(0, 3.7)]   // левое ребро
    [InlineData(4, 4)]     // противоположная вершина
    public void Граница_целиком_внутри(double x, double y)
    {
        // Arrange
        // Координаты на границе квадрата заданы в InlineData.

        // Act
        var contains = PolygonGeometry.Contains(Square, x, y);

        // Assert
        Assert.True(contains);
    }

    [Fact]
    public void Граница_наклонного_ребра_с_погрешностью_вычислений()
    {
        // Arrange
        Vertex[] triangle = [V(0, 0), V(0.3, 0.1), V(0, 0.7)];

        // Act
        // 0,1 + 0,2 = 0,30000000000000004 — точка лежит на ребре «на бумаге», а в числах чуть снаружи.
        var contains = PolygonGeometry.Contains(triangle, 0.1 + 0.2, 0.1);

        // Assert
        Assert.True(contains);
    }

    [Fact]
    public void Невыпуклый_полигон_выемка_снаружи()
    {
        // Arrange
        Vertex[] l = [V(0, 0), V(4, 0), V(4, 1), V(1, 1), V(1, 4), V(0, 4)];

        // Act
        var containsArm = PolygonGeometry.Contains(l, 0.5, 3);
        var containsNotch = PolygonGeometry.Contains(l, 3, 3);

        // Assert
        Assert.True(containsArm);
        Assert.False(containsNotch);
    }

    [Fact]
    public void Меньше_3_вершин_замкнуть_нельзя()
    {
        // Arrange
        Vertex[] draft = [V(5, 5), V(7, 5)];

        // Act
        var error = PolygonGeometry.CheckClose(draft);

        // Assert
        Assert.Equal("Нужно не меньше 3 вершин", error);
    }

    [Fact]
    public void Вершины_на_одной_прямой_замкнуть_нельзя()
    {
        // Arrange
        Vertex[] draft = [V(5, 5), V(6, 6), V(7, 7)];

        // Act
        var error = PolygonGeometry.CheckClose(draft);

        // Assert
        Assert.StartsWith("Вершины лежат на одной прямой", error);
    }

    [Fact]
    public void Вершина_внутри_другого_полигона_вложение()
    {
        // Arrange
        Vertex[] draft = [];
        var vertex = V(2, 2);

        // Act
        var error = PolygonGeometry.CheckNewVertex(draft, vertex);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void Вершина_в_углу_другого_полигона_касание()
    {
        // Arrange
        Vertex[] draft = [V(6, 6)];
        var vertex = V(4, 4);

        // Act
        var error = PolygonGeometry.CheckNewVertex(draft, vertex);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void Ребро_сквозь_другой_полигон_пересечение()
    {
        // Arrange
        // Вершины и рёбра проверяются только относительно своего контура.
        Vertex[] draft = [V(5, 1)];

        // Act
        var crossingError = PolygonGeometry.CheckNewVertex(draft, V(3, 3));
        var touchingError = PolygonGeometry.CheckNewVertex(draft, V(-1, 3));

        // Assert
        Assert.Null(crossingError);

        Assert.Null(touchingError);
    }

    [Fact]
    public void Ребро_вдоль_стороны_другого_полигона_касание()
    {
        // Arrange
        Vertex[] draft = [V(4, -2)];
        var vertex = V(4, 6);

        // Act
        var error = PolygonGeometry.CheckNewVertex(draft, vertex);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void Самопересечение_четвёртая_вершина_не_принята()
    {
        // Arrange
        Vertex[] draft = [V(5, 0), V(7, 2), V(7, 0)];

        // Act
        var error = PolygonGeometry.CheckNewVertex(draft, V(5, 2));

        // Assert
        Assert.Equal("Ребро пересекает сам рисуемый полигон", error);
    }

    [Fact]
    public void Ребро_назад_по_той_же_прямой_не_принято()
    {
        // Arrange
        Vertex[] draft = [V(5, 5), V(8, 5)];
        var vertex = V(6, 5);

        // Act
        var error = PolygonGeometry.CheckNewVertex(draft, vertex);

        // Assert
        Assert.NotNull(error);
    }

    [Fact]
    public void Повтор_вершины_не_принят()
    {
        // Arrange
        Vertex[] draft = [V(5, 5), V(8, 5)];
        var vertex = V(5, 5);

        // Act
        var error = PolygonGeometry.CheckNewVertex(draft, vertex);

        // Assert
        Assert.Equal("Вершина совпадает с уже поставленной", error);
    }

    [Fact]
    public void Нормальный_полигон_рядом_с_A_принимается_и_замыкается()
    {
        // Arrange
        var draft = new List<Vertex>();
        var vertexErrors = new List<string?>();

        // Act
        foreach (var v in new[] { V(5, 0), V(8, 0), V(8, 3), V(5, 3) })
        {
            vertexErrors.Add(PolygonGeometry.CheckNewVertex(draft, v));
            draft.Add(v);
        }
        var closingError = PolygonGeometry.CheckClose(draft);

        // Assert
        Assert.All(vertexErrors, error => Assert.Null(error));
        Assert.Null(closingError);
    }

    [Fact]
    public void Новый_полигон_вокруг_A_вложение_при_замыкании()
    {
        // Arrange
        Vertex[] around = [V(-1, -1), V(6, -1), V(6, 6), V(-1, 6)];

        // Act
        var error = PolygonGeometry.CheckClose(around);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void Замыкающее_ребро_пересекает_свой_полигон()
    {
        // Arrange
        // «Бантик» (5;0)(8;3)(8;0)(5;3): самопересечение ловится уже на четвёртой вершине.
        Vertex[] bow = [V(5, 0), V(8, 3), V(8, 0), V(5, 3)];

        // Act
        var vertexError = PolygonGeometry.CheckNewVertex(bow[..3], bow[3]);
        // Последнее ребро пересекает контур только при замыкании.
        var closeError = PolygonGeometry.CheckClose([V(5, 0), V(8, 0), V(5, 3), V(8, 3)]);

        // Assert
        Assert.NotNull(vertexError);

        // «Бантик» (5;0)(8;0)(5;3)(8;3): все вершины принимаются, а пересекает своё первое ребро только замыкание (8;3) → (5;0).
        Assert.Equal("Замыкающее ребро пересекает сам полигон", closeError);
    }

    [Fact]
    public void Замыкающее_ребро_касается_другого_полигона()
    {
        // Arrange
        Vertex[] draft = [V(4, 6), V(6, 6), V(6, -2), V(4, -2)];

        // Act
        var error = PolygonGeometry.CheckClose(draft);

        // Assert
        Assert.Null(error);
    }
}
