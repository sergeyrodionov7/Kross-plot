using System.Collections.Generic;

namespace CrossPlot.Chart;

/// <summary>
/// Изменение набора точек для асинхронного входа <see cref="CrossPlotModel.Connect"/> (ТЗ v2, п. 4; US-7).
/// Точку можно указать двумя способами:
/// — номером (с 0, как в <see cref="CrossPlotModel.Points"/> на момент применения) — так было в v2;
/// — постоянным ключом (<see cref="CrossPlotModel.PointKeys"/>, ТЗ v3, US-9) — ключ не меняется, когда другие точки
///   удаляют, поэтому несколько одновременных источников изменений не путают точки между собой.
/// </summary>
public abstract record PointChange
{
    /// <summary>Закрытый конструктор: наследниками могут быть только записи, объявленные ниже.</summary>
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

    /// <summary>Заменить значения точки с ключом <see cref="Key"/>. Точки уже нет — отказ <see cref="PointChangeRejectedKind.KeyMissing"/>.</summary>
    public sealed record UpdateKey(long Key, PlotPoint Point) : PointChange;

    /// <summary>Удалить точку с ключом <see cref="Key"/>; ключи остальных точек не меняются.</summary>
    public sealed record RemoveKey(long Key) : PointChange;

    /// <summary>Не рисовать точку с ключом <see cref="Key"/>.</summary>
    public sealed record HideKey(long Key) : PointChange;

    /// <summary>Снова рисовать точку с ключом <see cref="Key"/>.</summary>
    public sealed record ShowKey(long Key) : PointChange;
}

/// <summary>Почему изменение не применили.</summary>
public enum PointChangeRejectedKind
{
    /// <summary>Неверные значения: не число или C вне 0…100.</summary>
    Invalid,

    /// <summary>Номера точки нет в наборе.</summary>
    OutOfRange,

    /// <summary>Точки с таким ключом уже нет — обычно её удалили, пока изменение было в пути.</summary>
    KeyMissing,

    /// <summary>Добавление сверх предела <see cref="CrossPlotModel.MaxPoints"/>.</summary>
    Limit,

    /// <summary>Поток изменений завершился ошибкой; подключение закрыто.</summary>
    StreamFailed,
}

/// <summary>
/// Изменение, которое не применили, и почему.
/// <see cref="Change"/> — null, если ошибкой завершился сам поток изменений: тогда подключение закрыто.
/// <see cref="Kind"/> — вид отказа: по нему приложение решает, ошибка это или ожидаемая гонка (<see cref="PointChangeRejectedKind.KeyMissing"/>).
/// </summary>
public sealed record PointChangeRejected(PointChange? Change, string Reason,
    PointChangeRejectedKind Kind = PointChangeRejectedKind.Invalid);
