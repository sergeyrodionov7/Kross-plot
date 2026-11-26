using CrossPlot.Chart;

namespace CrossPlot.Tests;

/// <summary>Проверки делений оси (задача T3, история US-1, сценарий 1).</summary>
public class NiceAxisTests
{
    [Fact]
    public void Пример_из_таблицы_краёв_X_от_0_до_47_3()
    {
        // Arrange
        var min = 0;
        var max = 47.3;

        // Act
        var axis = NiceAxis.FromData(min, max);

        // Assert
        Assert.Equal(10, axis.Step);
        Assert.Equal([0, 10, 20, 30, 40, 50], axis.Ticks());
        Assert.Equal(0, axis.Decimals);
    }

    [Fact]
    public void Пример_из_таблицы_краёв_Y_от_минус_1_до_2()
    {
        // Arrange
        var min = -1;
        var max = 2;

        // Act
        var axis = NiceAxis.FromData(min, max);

        // Assert
        Assert.Equal(0.5, axis.Step);
        Assert.Equal([-1, -0.5, 0, 0.5, 1, 1.5, 2], axis.Ticks());
        Assert.Equal(1, axis.Decimals);
    }

    [Theory]
    [InlineData(9.46, 10)]
    [InlineData(0.6, 0.5)]
    [InlineData(3, 2)]
    [InlineData(3.3, 5)]
    [InlineData(0.0013, 0.001)]
    [InlineData(70_000, 50_000)]
    public void Шаг_ближайший_из_ряда_1_2_5(double raw, double expected)
    {
        // Arrange
        // Шаг и эталон заданы в InlineData.

        // Act
        var step = NiceAxis.NiceStep(raw);

        // Assert
        Assert.Equal(expected, step, 12);
    }

    [Fact]
    public void Ось_накрывает_данные_целиком()
    {
        // Arrange
        var min = -3.7;
        var max = 12.2;

        // Act
        var axis = NiceAxis.FromData(min, max);

        // Assert
        Assert.True(axis.Min <= -3.7 && axis.Max >= 12.2);
        Assert.Equal(5, axis.Step);
        Assert.Equal([-5, 0, 5, 10, 15], axis.Ticks());
    }

    [Fact]
    public void Все_значения_одинаковые_ось_не_схлопывается()
    {
        // Arrange
        var min = 7;
        var max = 7;

        // Act
        var axis = NiceAxis.FromData(min, max);

        // Assert
        Assert.True(axis.Max > axis.Min);
        Assert.InRange(7, axis.Min, axis.Max);
    }

    [Fact]
    public void Ноль_без_минуса_и_без_хвостов()
    {
        // Arrange
        var min = -0.3;
        var max = 0.3;

        // Act
        var axis = NiceAxis.FromData(min, max);

        // Assert
        Assert.Contains(0.0, axis.Ticks());
        Assert.DoesNotContain(axis.Ticks(), t => t != 0 && Math.Abs(t) < 1e-12);
        Assert.Equal([-0.3, -0.2, -0.1, 0, 0.1, 0.2, 0.3], axis.Ticks());
    }
}
