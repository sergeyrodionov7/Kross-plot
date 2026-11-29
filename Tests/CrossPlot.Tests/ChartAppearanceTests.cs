using Avalonia.Media;
using CrossPlot.Chart;
using CrossPlot.Services.Scripting;
using SkiaSharp;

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

/// <summary>Шрифт имён полигонов: кириллица читается и там, где в системном шрифте её нет (T22, US-8, сценарий 2).</summary>
public class NameTypefaceTests
{
    // Символ из области частного использования: его нет ни в одном обычном шрифте.
    private const string Missing = "";

    [Fact]
    public void Если_все_символы_есть_в_основном_шрифте_запасной_не_ищется()
    {
        // Arrange
        var primary = SKTypeface.Default;
        var asked = false;

        // Act
        var result = NameTypeface.For("AB P27", primary, _ => { asked = true; return null; });

        // Assert
        Assert.Same(primary, result);
        Assert.False(asked);
    }

    [Fact]
    public void Если_символа_нет_берётся_шрифт_в_котором_он_есть()
    {
        // Arrange
        var primary = SKTypeface.Default;
        // Не освобождаем: Skia может отдать общий системный объект шрифта.
        var fallback = SKTypeface.FromFamilyName(null, SKFontStyle.Italic);
        int? askedFor = null;

        // Act
        var result = NameTypeface.For("A" + Missing, primary, c => { askedFor = c; return fallback; });

        // Assert
        Assert.Same(fallback, result);
        Assert.Equal(0xE000, askedFor);
    }

    [Fact]
    public void Если_запасного_шрифта_нет_остаётся_основной()
    {
        // Arrange
        var primary = SKTypeface.Default;

        // Act
        var result = NameTypeface.For(Missing, primary, _ => null);

        // Assert
        Assert.Same(primary, result);
    }

    [Fact]
    public void Для_кириллического_имени_выбранный_шрифт_содержит_кириллицу()
    {
        // Arrange
        var text = "Полигон Ж";

        // Act
        var typeface = NameTypeface.For(text);

        // Assert
        Assert.True(typeface.ContainsGlyph('Ж'));
        Assert.True(typeface.ContainsGlyph('П'));
    }
}

public class NormalizeTests
{
    [Theory]
    [InlineData(-0.01, 0)]
    [InlineData(100.01, 0)]
    [InlineData(0, 0)]
    [InlineData(100, 100)]
    [InlineData(42, 42)]
    [InlineData(double.MaxValue, 0)]
    public void Нормализация_сохраняет_координаты(double c, double expected)
    {
        // Arrange
        // Входное и ожидаемое C заданы в InlineData.

        // Act
        var point = new PlotPoint(1, 2, c).Normalize();

        // Assert
        Assert.Equal(new PlotPoint(1, 2, expected), point);
    }

    /// <summary>Проверяет отказ нормализации для NaN и обеих бесконечностей вместо их замены нулём.</summary>
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Нечисловое_C_остаётся_ошибкой(double c)
    {
        // Arrange
        // Недопустимое C задано в InlineData.

        // Act
        var error = Record.Exception(() => { _ = new PlotPoint(1, 2, c).Normalize(); });

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Шкала_для_вышедшего_значения_возвращает_цвет_нуля(double c)
    {
        // Arrange
        var scale = new ColorScale([new(0, Colors.Red), new(100, Colors.Blue)]);

        // Act
        var color = scale.ColorAt(c);

        // Assert
        Assert.Equal(Colors.Red, color);
    }

    [Fact]
    public async Task Скрипт_возвращает_C_к_нулю()
    {
        // Arrange
        var (script, errors) = PointScript.Compile("return Point(x+1,y+2,101);");
        var compiledScript = script ?? throw new InvalidOperationException(string.Join(Environment.NewLine, errors));

        // Act
        var point = await compiledScript.RunAsync(new(1, 2, 50), TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(errors);
        Assert.Equal(new PlotPoint(2, 4, 0), point);
    }
}
