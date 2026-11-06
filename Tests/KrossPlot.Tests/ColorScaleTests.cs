using Avalonia.Media;
using KrossPlot.Chart;

namespace KrossPlot.Tests;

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
        Assert.Equal(Color.Parse(expected), RedToBlue.ColorAt(c));
    }

    [Fact]
    public void Одна_опора_сплошной_цвет()
    {
        var scale = new ColorScale([new ColorStop(30, Red)]);

        Assert.Equal(Red, scale.ColorAt(0));
        Assert.Equal(Red, scale.ColorAt(100));
    }

    [Fact]
    public void Левее_первой_и_правее_последней_опоры_их_цвет()
    {
        var scale = new ColorScale([new ColorStop(20, Red), new ColorStop(80, Blue)]);

        Assert.Equal(Red, scale.ColorAt(5));
        Assert.Equal(Blue, scale.ColorAt(95));
    }

    [Fact]
    public void Опоры_сортируются_по_значению()
    {
        var scale = new ColorScale([new ColorStop(100, Blue), new ColorStop(0, Red)]);

        Assert.Equal([0.0, 100.0], scale.Stops.Select(s => s.Position));
        Assert.Equal(Color.Parse("#990066"), scale.ColorAt(40));
    }

    [Fact]
    public void Радуга_по_умолчанию_7_опор_от_красного_до_фиолетового()
    {
        var rainbow = ColorScale.Rainbow;

        Assert.Equal(7, rainbow.Stops.Count);
        Assert.Equal(Red, rainbow.ColorAt(0));
        Assert.Equal(Color.Parse("#8B00FF"), rainbow.ColorAt(100));
        Assert.Equal(Color.Parse("#00C000"), rainbow.ColorAt(50));
    }

    [Fact]
    public void Больше_10_опор_нельзя()
    {
        var stops = Enumerable.Range(0, 11).Select(i => new ColorStop(i * 10, Red));

        Assert.Throws<ArgumentException>(() => new ColorScale(stops));
    }

    [Fact]
    public void Без_опор_нельзя()
    {
        Assert.Throws<ArgumentException>(() => new ColorScale([]));
    }

    [Fact]
    public void Опора_вне_0_100_нельзя()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ColorScale([new ColorStop(101, Red)]));
    }
}
