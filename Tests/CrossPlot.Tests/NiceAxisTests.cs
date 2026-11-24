using CrossPlot.Chart;

namespace CrossPlot.Tests;

/// <summary>Проверки делений оси (задача T3, история US-1, сценарий 1).</summary>
public class NiceAxisTests
{
    /// <summary>Проверяемый сценарий: Пример из таблицы краёв X от 0 до 47 3.</summary>
    [Fact]
    public void Пример_из_таблицы_краёв_X_от_0_до_47_3()
    {
        var axis = NiceAxis.FromData(0, 47.3);

        Assert.Equal(10, axis.Step);
        Assert.Equal([0, 10, 20, 30, 40, 50], axis.Ticks());
        Assert.Equal(0, axis.Decimals);
    }

    /// <summary>Проверяемый сценарий: Пример из таблицы краёв Y от минус 1 до 2.</summary>
    [Fact]
    public void Пример_из_таблицы_краёв_Y_от_минус_1_до_2()
    {
        var axis = NiceAxis.FromData(-1, 2);

        Assert.Equal(0.5, axis.Step);
        Assert.Equal([-1, -0.5, 0, 0.5, 1, 1.5, 2], axis.Ticks());
        Assert.Equal(1, axis.Decimals);
    }

    /// <summary>Проверяемый сценарий: Шаг ближайший из ряда 1 2 5.</summary>
    [Theory]
    [InlineData(9.46, 10)]
    [InlineData(0.6, 0.5)]
    [InlineData(3, 2)]
    [InlineData(3.3, 5)]
    [InlineData(0.0013, 0.001)]
    [InlineData(70_000, 50_000)]
    public void Шаг_ближайший_из_ряда_1_2_5(double raw, double expected)
    {
        Assert.Equal(expected, NiceAxis.NiceStep(raw), 12);
    }

    /// <summary>Проверяемый сценарий: Ось накрывает данные целиком.</summary>
    [Fact]
    public void Ось_накрывает_данные_целиком()
    {
        var axis = NiceAxis.FromData(-3.7, 12.2);

        Assert.True(axis.Min <= -3.7 && axis.Max >= 12.2);
        Assert.Equal(5, axis.Step);
        Assert.Equal([-5, 0, 5, 10, 15], axis.Ticks());
    }

    /// <summary>Проверяемый сценарий: Все значения одинаковые ось не схлопывается.</summary>
    [Fact]
    public void Все_значения_одинаковые_ось_не_схлопывается()
    {
        var axis = NiceAxis.FromData(7, 7);

        Assert.True(axis.Max > axis.Min);
        Assert.InRange(7, axis.Min, axis.Max);
    }

    /// <summary>Проверяемый сценарий: Ноль без минуса и без хвостов.</summary>
    [Fact]
    public void Ноль_без_минуса_и_без_хвостов()
    {
        var axis = NiceAxis.FromData(-0.3, 0.3);

        Assert.Contains(0.0, axis.Ticks());
        Assert.DoesNotContain(axis.Ticks(), t => t != 0 && Math.Abs(t) < 1e-12);
        Assert.Equal([-0.3, -0.2, -0.1, 0, 0.1, 0.2, 0.3], axis.Ticks());
    }
}
