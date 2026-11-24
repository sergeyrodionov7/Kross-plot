using Avalonia.Media;
using CrossPlot.Chart;
using CrossPlot.Services.Scripting;

namespace CrossPlot.Tests;

public class NormalizeTests
{
    /// <summary>Проверяемый сценарий: Нормализация сохраняет координаты.</summary>
    [Theory]
    [InlineData(-0.01, 0)]
    [InlineData(100.01, 0)]
    [InlineData(0, 0)]
    [InlineData(100, 100)]
    [InlineData(42, 42)]
    [InlineData(double.MaxValue, 0)]
    public void Нормализация_сохраняет_координаты(double c, double expected)
    {
        Assert.Equal(new PlotPoint(1, 2, expected), new PlotPoint(1, 2, c).Normalize());
    }

    /// <summary>Проверяет отказ нормализации для NaN и обеих бесконечностей вместо их замены нулём.</summary>
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Нечисловое_C_остаётся_ошибкой(double c)
    {
        Assert.Throws<ArgumentException>(() => new PlotPoint(1, 2, c).Normalize());
    }

    /// <summary>Проверяемый сценарий: Шкала для вышедшего значения возвращает цвет нуля.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Шкала_для_вышедшего_значения_возвращает_цвет_нуля(double c)
    {
        var scale = new ColorScale([new(0, Colors.Red), new(100, Colors.Blue)]);
        Assert.Equal(Colors.Red, scale.ColorAt(c));
    }

    /// <summary>Проверяемый сценарий: Скрипт возвращает C к нулю.</summary>
    [Fact]
    public async Task Скрипт_возвращает_C_к_нулю()
    {
        var (script, errors) = PointScript.Compile("return Point(x+1,y+2,101);");
        Assert.Empty(errors);
        Assert.Equal(new PlotPoint(2, 4, 0), await script!.RunAsync(new(1, 2, 50), TestContext.Current.CancellationToken));
    }
}
