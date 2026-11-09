using System.Collections.Generic;

namespace KrossPlot.Chart;

/// <summary>
/// Изменение набора точек для асинхронного входа <see cref="CrossPlotModel.Connect"/> (ТЗ v2, п. 4; US-7).
/// Номера точек — с 0, как в <see cref="CrossPlotModel.Points"/> на момент применения изменения.
/// </summary>
public abstract record PointChange
{
    private PointChange() { }

    /// <summary>Заменить весь набор. Скрытые точки при этом снова видны: номера у нового набора свои.</summary>
    public sealed record Replace(IReadOnlyList<PlotPoint> Points) : PointChange;

    /// <summary>Добавить точку в конец.</summary>
    public sealed record Add(PlotPoint Point) : PointChange;

    /// <summary>Заменить значения точки с номером <see cref="Index"/>.</summary>
    public sealed record Update(int Index, PlotPoint Point) : PointChange;

    /// <summary>Удалить точку; номера следующих точек уменьшаются на 1.</summary>
    public sealed record Remove(int Index) : PointChange;

    /// <summary>Не рисовать точку (например, пока её пересчитывают).</summary>
    public sealed record Hide(int Index) : PointChange;

    /// <summary>Снова рисовать скрытую точку.</summary>
    public sealed record Show(int Index) : PointChange;
}

/// <summary>
/// Изменение, которое не применили, и почему.
/// <see cref="Change"/> — null, если ошибкой завершился сам поток изменений: тогда подключение закрыто.
/// </summary>
public sealed record PointChangeRejected(PointChange? Change, string Reason);
