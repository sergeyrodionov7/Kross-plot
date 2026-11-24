using System;

namespace CrossPlot.Chart;

/// <summary>Точка кросс-плота: координаты X, Y и значение C (0…100), по которому выбирается её цвет.</summary>
public readonly record struct PlotPoint(double X, double Y, double C)
{
    /// <summary>Проверяет числа и возвращает C к нулю при выходе за шкалу.</summary>
    public PlotPoint Normalize()
    {
        if (!double.IsFinite(X) || !double.IsFinite(Y) || !double.IsFinite(C))
            throw new ArgumentException("Координаты и C должны быть конечными числами.");
        return C is < 0 or > 100 ? this with { C = 0 } : this;
    }
}
