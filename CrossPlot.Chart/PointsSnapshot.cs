using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace CrossPlot.Chart;

/// <summary>Неизменяемый снимок координат с постоянными ключами по возрастанию.</summary>
public sealed class PointsSnapshot
{
    /// <summary>Пустой снимок: точек нет.</summary>
    public static readonly PointsSnapshot Empty = new([], []);

    private readonly long[] _keys;
    private readonly PlotPoint[] _points;
    private readonly ReadOnlyCollection<long> _readOnlyKeys;
    private readonly ReadOnlyCollection<PlotPoint> _readOnlyPoints;

    /// <summary>Снимок из ключей и точек одинаковой длины; ключи — по возрастанию.</summary>
    public PointsSnapshot(IReadOnlyList<long> keys, IReadOnlyList<PlotPoint> points)
    {
        if (keys.Count != points.Count)
            throw new ArgumentException("Ключей должно быть столько же, сколько точек.", nameof(keys));
        _keys = [.. keys];
        _points = [.. points];
        _readOnlyKeys = Array.AsReadOnly(_keys);
        _readOnlyPoints = Array.AsReadOnly(_points);
    }

    /// <summary>Снимок, где ключи совпадают с номерами точек (0, 1, 2 …).</summary>
    public static PointsSnapshot FromPoints(IReadOnlyList<PlotPoint> points)
    {
        var keys = new long[points.Count];
        for (var i = 0; i < keys.Length; i++)
            keys[i] = i;
        return new PointsSnapshot(keys, points);
    }

    /// <summary>Сколько точек в снимке.</summary>
    public int Count => _keys.Length;

    /// <summary>Ключи точек по порядку (по возрастанию).</summary>
    public IReadOnlyList<long> Keys => _readOnlyKeys;

    /// <summary>Точки в том же порядке, что и ключи.</summary>
    public IReadOnlyList<PlotPoint> Points => _readOnlyPoints;

    /// <summary>Номер точки с этим ключом или −1, если такой точки в снимке нет.</summary>
    public int IndexOf(long key)
    {
        var i = Array.BinarySearch(_keys, key);
        return i >= 0 ? i : -1;
    }

    /// <summary>Есть ли точка с этим ключом; если есть — её значения.</summary>
    public bool TryGet(long key, out PlotPoint point)
    {
        var i = IndexOf(key);
        point = i >= 0 ? _points[i] : default;
        return i >= 0;
    }
}
