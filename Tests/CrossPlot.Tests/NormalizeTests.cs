using Avalonia.Media;
using CrossPlot.Chart;
using CrossPlot.Services.Scripting;

namespace CrossPlot.Tests;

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
