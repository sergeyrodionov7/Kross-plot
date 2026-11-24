using Avalonia.Media;
using CrossPlot.Chart;

namespace CrossPlot.Tests;

/// <summary>Проверки цветовой шкалы (задача T5, история US-2, сценарий 1).</summary>
public class ColorScaleTests
{
    private static readonly Color Red = Color.Parse("#FF0000");
    private static readonly Color Blue = Color.Parse("#0000FF");

    private static readonly ColorScale RedToBlue = new([new ColorStop(0, Red), new ColorStop(100, Blue)]);

    /// <summary>Проверяемый сценарий: Эталонный пример смесь красного и синего.</summary>
    [Theory]
    [InlineData(40, "#990066")]   // эталонный пример этапа 2
    [InlineData(100, "#0000FF")]
    [InlineData(0, "#FF0000")]
    [InlineData(50, "#800080")]
    public void Эталонный_пример_смесь_красного_и_синего(double c, string expected)
    {
        Assert.Equal(Color.Parse(expected), RedToBlue.ColorAt(c));
    }

    /// <summary>Проверяемый сценарий: Одна опора сплошной цвет.</summary>
    [Fact]
    public void Одна_опора_сплошной_цвет()
    {
        var scale = new ColorScale([new ColorStop(30, Red)]);

        Assert.Equal(Red, scale.ColorAt(0));
        Assert.Equal(Red, scale.ColorAt(100));
    }

    /// <summary>Проверяемый сценарий: Левее первой и правее последней опоры их цвет.</summary>
    [Fact]
    public void Левее_первой_и_правее_последней_опоры_их_цвет()
    {
        var scale = new ColorScale([new ColorStop(20, Red), new ColorStop(80, Blue)]);

        Assert.Equal(Red, scale.ColorAt(5));
        Assert.Equal(Blue, scale.ColorAt(95));
    }

    /// <summary>Проверяемый сценарий: Опоры сортируются по значению.</summary>
    [Fact]
    public void Опоры_сортируются_по_значению()
    {
        var scale = new ColorScale([new ColorStop(100, Blue), new ColorStop(0, Red)]);

        Assert.Equal([0.0, 100.0], scale.Stops.Select(s => s.Position));
        Assert.Equal(Color.Parse("#990066"), scale.ColorAt(40));
    }

    /// <summary>Проверяемый сценарий: Радуга по умолчанию 7 опор от красного до фиолетового.</summary>
    [Fact]
    public void Радуга_по_умолчанию_7_опор_от_красного_до_фиолетового()
    {
        var rainbow = ColorScale.Rainbow;

        Assert.Equal(7, rainbow.Stops.Count);
        Assert.Equal(Red, rainbow.ColorAt(0));
        Assert.Equal(Color.Parse("#8B00FF"), rainbow.ColorAt(100));
        Assert.Equal(Color.Parse("#00C000"), rainbow.ColorAt(50));
    }

    /// <summary>Проверяемый сценарий: Больше 10 опор нельзя.</summary>
    [Fact]
    public void Больше_10_опор_нельзя()
    {
        var stops = Enumerable.Range(0, 11).Select(i => new ColorStop(i * 10, Red));

        Assert.Throws<ArgumentException>(() => new ColorScale(stops));
    }

    /// <summary>Проверяемый сценарий: Без опор нельзя.</summary>
    [Fact]
    public void Без_опор_нельзя()
    {
        Assert.Throws<ArgumentException>(() => new ColorScale([]));
    }

    /// <summary>Проверяемый сценарий: Опора вне 0 100 нельзя.</summary>
    [Fact]
    public void Опора_вне_0_100_нельзя()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ColorScale([new ColorStop(101, Red)]));
    }

    // --- Правка шкалы (задача T6, история US-2, сценарии 2 и 3) ---

    [Fact]
    public void Добавленная_опора_встаёт_по_порядку_и_меняет_градиент()
    {
        var green = Color.Parse("#00FF00");

        var (scale, index) = RedToBlue.WithAdded(new ColorStop(50, green));

        Assert.Equal(1, index);
        Assert.Equal(3, scale.Stops.Count);
        Assert.Equal(green, scale.ColorAt(50));
        Assert.Equal(Color.Parse("#33CC00"), scale.ColorAt(40)); // между красным (0) и зелёным (50)
        Assert.Equal(2, RedToBlue.Stops.Count); // исходная шкала не меняется
    }

    /// <summary>Проверяемый сценарий: Одиннадцатую опору добавить нельзя.</summary>
    [Fact]
    public void Одиннадцатую_опору_добавить_нельзя()
    {
        var full = new ColorScale(Enumerable.Range(0, 10).Select(i => new ColorStop(i * 10, Red)));

        Assert.False(full.CanAdd);
        Assert.Throws<InvalidOperationException>(() => full.WithAdded(new ColorStop(55, Blue)));
    }

    /// <summary>Проверяемый сценарий: Сдвиг опоры за соседку меняет порядок и обрезается до 0 100.</summary>
    [Fact]
    public void Сдвиг_опоры_за_соседку_меняет_порядок_и_обрезается_до_0_100()
    {
        var (scale, index) = RedToBlue.WithMoved(0, 150);

        Assert.Equal(1, index);
        Assert.Equal([100.0, 100.0], scale.Stops.Select(s => s.Position));

        var (back, backIndex) = scale.WithMoved(index, -20);
        Assert.Equal(0, backIndex);
        Assert.Equal(0, back.Stops[0].Position);
    }

    /// <summary>Проверяемый сценарий: Перекраска опоры.</summary>
    [Fact]
    public void Перекраска_опоры()
    {
        var green = Color.Parse("#00FF00");

        var scale = RedToBlue.WithColor(1, green);

        Assert.Equal(green, scale.ColorAt(100));
        Assert.Equal(Red, scale.ColorAt(0));
    }

    /// <summary>Проверяемый сценарий: Удаление опоры и запрет удалить последнюю.</summary>
    [Fact]
    public void Удаление_опоры_и_запрет_удалить_последнюю()
    {
        var one = RedToBlue.WithRemoved(0);

        Assert.Single(one.Stops);
        Assert.Equal(Blue, one.ColorAt(0)); // одна опора — сплошной цвет
        Assert.False(one.CanRemove);
        Assert.Throws<InvalidOperationException>(() => one.WithRemoved(0));
    }
}
