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

    /// <summary>
    /// Деления для диапазона, который задал пользователь: края оси — ровно его значения,
    /// внутри — круглые деления с шагом 1·2·5×10ⁿ. Пример: 3…47,3 → 3, 10, 20, 30, 40, 47,3.
    /// </summary>
    public static NiceAxis ForRange(AxisRange range) =>
        new(range.Min, range.Max, NiceStep((range.Max - range.Min) / TargetDivisions));

    /// <summary>
    /// Значения делений: первое — Min, последнее — Max, между ними — кратные шагу.
    /// Деление ближе трети шага к краю пропускается, чтобы подписи не наезжали друг на друга.
    /// Ноль приходит точным нулём, без «−0» и хвостов вроде 1e-17.
    /// </summary>
    public IReadOnlyList<double> Ticks()
    {
        var ticks = new List<double> { Clean(Min) };
        var minGap = Step / 3;
        for (var k = Math.Ceiling(Min / Step - 1e-9); k * Step < Max - minGap; k++)
        {
            var value = k * Step;
            if (value - Min > minGap)
                ticks.Add(Clean(value));
        }
        ticks.Add(Clean(Max));
        return ticks;
    }

    /// <summary>Убирает погрешность вычислений: значение возле нуля становится ровно 0, остальные округляются (0,30000000004 → 0,3).</summary>
    private double Clean(double value) =>
        Math.Abs(value) < Step * 1e-9 ? 0 : Math.Round(value, Decimals + 6);

    /// <summary>Сколько знаков после запятой нужно подписям, чтобы шаг был виден (шаг 0,5 → 1 знак, шаг 10 → 0).</summary>
    public int Decimals => Math.Max(0, (int)-Math.Floor(Math.Log10(Step) + 1e-9));

    /// <summary>
    /// Текст подписи деления. Знаков после запятой — сколько нужно шагу, а у краёв оси, заданных
    /// пользователем, — сколько нужно самому значению (47,3 не превратится в «47»), но не больше 6.
    /// </summary>
    public string Format(double value, IFormatProvider culture)
    {
        var decimals = Decimals;
        while (decimals < 6 && Math.Abs(Math.Round(value, decimals) - value) > Math.Abs(value) * 1e-12 + 1e-12)
            decimals++;
        return value.ToString("F" + decimals, culture);
    }
}
