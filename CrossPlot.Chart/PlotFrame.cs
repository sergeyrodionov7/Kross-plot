using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;

namespace CrossPlot.Chart;

/// <summary>Неизменяемые точки и скрытие одного опубликованного состояния.</summary>
public sealed class PlotFrame
{
    /// <summary>Пустой кадр.</summary>
    public static PlotFrame Empty { get; } = new(PointsSnapshot.Empty, [], 0, 0);

    /// <summary>Создаёт кадр из согласованного снимка и скрытых ключей.</summary>
    public PlotFrame(PointsSnapshot snapshot, IEnumerable<long> hiddenKeys, long generation, long version)
    {
        Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        var hidden = hiddenKeys.ToHashSet();
        HiddenIndices = Enumerable.Range(0, snapshot.Count)
            .Where(index => hidden.Contains(snapshot.Keys[index])).ToFrozenSet();
        Generation = generation;
        Version = version;
    }

    /// <summary>Ключи и координаты в порядке ключей.</summary>
    public PointsSnapshot Snapshot { get; }

    /// <summary>Индексы скрытых точек в этом же снимке.</summary>
    public IReadOnlySet<int> HiddenIndices { get; }

    /// <summary>Поколение источника.</summary>
    public long Generation { get; }

    /// <summary>Последовательный номер публикации.</summary>
    public long Version { get; }
}
