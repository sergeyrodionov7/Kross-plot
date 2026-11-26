using Avalonia.Media;
using CrossPlot.Chart;

namespace CrossPlot.Tests;

/// <summary>Проверки цветовой шкалы (задача T5, история US-2, сценарий 1).</summary>
public class ColorScaleTests
{
    private static readonly Color Red = Color.Parse("#FF0000");
    private static readonly Color Blue = Color.Parse("#0000FF");

    private static readonly ColorScale RedToBlue = new([new ColorStop(0, Red), new ColorStop(100, Blue)]);

    [Theory]
    [InlineData(40, "#990066")]   // эталонный пример этапа 2
    [InlineData(100, "#0000FF")]
    [InlineData(0, "#FF0000")]
    [InlineData(50, "#800080")]
    public void Эталонный_пример_смесь_красного_и_синего(double c, string expected)
    {
        // Arrange
        // Эталонный цвет задан в InlineData.

        // Act
        var color = RedToBlue.ColorAt(c);

        // Assert
        Assert.Equal(Color.Parse(expected), color);
    }

    [Fact]
    public void Одна_опора_сплошной_цвет()
    {
        // Arrange
        var scale = new ColorScale([new ColorStop(30, Red)]);

        // Act
        var startColor = scale.ColorAt(0);
        var endColor = scale.ColorAt(100);

        // Assert
        Assert.Equal(Red, startColor);
        Assert.Equal(Red, endColor);
    }

    [Fact]
    public void Левее_первой_и_правее_последней_опоры_их_цвет()
    {
        // Arrange
        var scale = new ColorScale([new ColorStop(20, Red), new ColorStop(80, Blue)]);

        // Act
        var startColor = scale.ColorAt(5);
        var endColor = scale.ColorAt(95);

        // Assert
        Assert.Equal(Red, startColor);
        Assert.Equal(Blue, endColor);
    }

    [Fact]
    public void Опоры_сортируются_по_значению()
    {
        // Arrange
        ColorStop[] stops = [new(100, Blue), new(0, Red)];

        // Act
        var scale = new ColorScale(stops);

        // Assert
        Assert.Equal([0.0, 100.0], scale.Stops.Select(s => s.Position));
        Assert.Equal(Color.Parse("#990066"), scale.ColorAt(40));
    }

    [Fact]
    public void Радуга_по_умолчанию_7_опор_от_красного_до_фиолетового()
    {
        // Arrange
        var expectedMiddle = Color.Parse("#00C000");

        // Act
        var rainbow = ColorScale.Rainbow;

        // Assert
        Assert.Equal(7, rainbow.Stops.Count);
        Assert.Equal(Red, rainbow.ColorAt(0));
        Assert.Equal(Color.Parse("#8B00FF"), rainbow.ColorAt(100));
        Assert.Equal(expectedMiddle, rainbow.ColorAt(50));
    }

    [Fact]
    public void Больше_10_опор_нельзя()
    {
        // Arrange
        var stops = Enumerable.Range(0, 11).Select(i => new ColorStop(i * 10, Red));

        // Act
        var error = Record.Exception(() => { _ = new ColorScale(stops); });

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Без_опор_нельзя()
    {
        // Arrange
        ColorStop[] stops = [];

        // Act
        var error = Record.Exception(() => { _ = new ColorScale(stops); });

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Опора_вне_0_100_нельзя()
    {
        // Arrange
        ColorStop[] stops = [new ColorStop(101, Red)];

        // Act
        var error = Record.Exception(() => { _ = new ColorScale(stops); });

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    // --- Правка шкалы (задача T6, история US-2, сценарии 2 и 3) ---

    [Fact]
    public void Добавленная_опора_встаёт_по_порядку_и_меняет_градиент()
    {
        // Arrange
        var green = Color.Parse("#00FF00");

        // Act
        var (scale, index) = RedToBlue.WithAdded(new ColorStop(50, green));

        // Assert
        Assert.Equal(1, index);
        Assert.Equal(3, scale.Stops.Count);
        Assert.Equal(green, scale.ColorAt(50));
        Assert.Equal(Color.Parse("#33CC00"), scale.ColorAt(40)); // между красным (0) и зелёным (50)
        Assert.Equal(2, RedToBlue.Stops.Count); // исходная шкала не меняется
    }

    [Fact]
    public void Одиннадцатую_опору_добавить_нельзя()
    {
        // Arrange
        var full = new ColorScale(Enumerable.Range(0, 10).Select(i => new ColorStop(i * 10, Red)));

        // Act
        var error = Record.Exception(() => { _ = full.WithAdded(new ColorStop(55, Blue)); });

        // Assert
        Assert.False(full.CanAdd);
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void Сдвиг_опоры_за_соседку_меняет_порядок_и_обрезается_до_0_100()
    {
        // Arrange
        var original = RedToBlue;

        // Act
        var (scale, index) = original.WithMoved(0, 150);
        var (back, backIndex) = scale.WithMoved(index, -20);

        // Assert
        Assert.Equal(1, index);
        Assert.Equal([100.0, 100.0], scale.Stops.Select(s => s.Position));
        Assert.Equal(0, backIndex);
        Assert.Equal(0, back.Stops[0].Position);
    }

    [Fact]
    public void Перекраска_опоры()
    {
        // Arrange
        var green = Color.Parse("#00FF00");

        // Act
        var scale = RedToBlue.WithColor(1, green);

        // Assert
        Assert.Equal(green, scale.ColorAt(100));
        Assert.Equal(Red, scale.ColorAt(0));
    }

    [Fact]
    public void Удаление_опоры_и_запрет_удалить_последнюю()
    {
        // Arrange
        var original = RedToBlue;

        // Act
        var one = original.WithRemoved(0);
        var error = Record.Exception(() => { _ = one.WithRemoved(0); });

        // Assert
        Assert.Single(one.Stops);
        Assert.Equal(Blue, one.ColorAt(0)); // одна опора — сплошной цвет
        Assert.False(one.CanRemove);
        Assert.IsType<InvalidOperationException>(error);
    }
}
