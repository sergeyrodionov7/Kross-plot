using System;
using System.Collections.Generic;

namespace KrossPlot.Chart;

/// <summary>
/// Деления оси: границы, шаг и значения подписей.
/// Шаг берётся из ряда 1·2·5×10ⁿ — тот, что ближе всего к «диапазон / 5»,
/// а границы оси округляются до ближайших делений снаружи данных.
/// Пример: данные 0…47,3 → шаг 10, деления 0, 10 … 50; данные −1…2 → шаг 0,5, деления −1, −0,5 … 2.
/// </summary>
public readonly record struct NiceAxis(double Min, double Max, double Step)
{
    /// <summary>Сколько делений хотим примерно видеть на оси.</summary>
    public const int TargetDivisions = 5;

    /// <summary>Подбирает деления для данных от <paramref name="dataMin"/> до <paramref name="dataMax"/>.</summary>
    public static NiceAxis FromData(double dataMin, double dataMax)
    {
        if (dataMin > dataMax)
            (dataMin, dataMax) = (dataMax, dataMin);

        var span = dataMax - dataMin;
        if (span <= 0)
        {
            // Все значения одинаковые: делаем ось шириной в единицу того же порядка, что и само значение.
            var unit = dataMin == 0 ? 1 : NiceStep(Math.Abs(dataMin));
            dataMin -= unit / 2;
            dataMax += unit / 2;
            span = dataMax - dataMin;
        }

        var step = NiceStep(span / TargetDivisions);
        var min = Math.Floor(dataMin / step + 1e-9) * step;
        var max = Math.Ceiling(dataMax / step - 1e-9) * step;
        return new NiceAxis(min, max, step);
    }

    /// <summary>Ближайшее к <paramref name="raw"/> число вида 1, 2 или 5 × 10ⁿ (сравнение в логарифмах).</summary>
    public static double NiceStep(double raw)
    {
        if (!(raw > 0) || double.IsInfinity(raw))
            throw new ArgumentOutOfRangeException(nameof(raw), raw, "Шаг должен быть положительным конечным числом.");

        var power = Math.Floor(Math.Log10(raw));
        var best = double.NaN;
        var bestDistance = double.MaxValue;
        // Смотрим соседние порядки, чтобы 9,46 нашло 10, а не только 5.
        for (var p = power - 1; p <= power + 1; p++)
        {
            foreach (var m in (ReadOnlySpan<double>)[1, 2, 5])
            {
                var candidate = m * Math.Pow(10, p);
                var distance = Math.Abs(Math.Log(candidate / raw));
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }
        }
        return best;
    }

    /// <summary>Значения делений от Min до Max включительно. Ноль приходит точным нулём, без «−0» и хвостов вроде 1e-17.</summary>
    public IReadOnlyList<double> Ticks()
    {
        var count = (int)Math.Round((Max - Min) / Step);
        var ticks = new double[count + 1];
        for (var i = 0; i <= count; i++)
        {
            var value = Min + i * Step;
            ticks[i] = Math.Abs(value) < Step * 1e-9 ? 0 : Math.Round(value, Decimals + 2);
        }
        return ticks;
    }

    /// <summary>Сколько знаков после запятой нужно подписям, чтобы шаг был виден (шаг 0,5 → 1 знак, шаг 10 → 0).</summary>
    public int Decimals => Math.Max(0, (int)-Math.Floor(Math.Log10(Step) + 1e-9));
}
