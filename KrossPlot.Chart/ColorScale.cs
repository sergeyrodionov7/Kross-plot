using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;

namespace KrossPlot.Chart;

/// <summary>Опорная точка шкалы: значение C (0…100) и цвет, который ему соответствует.</summary>
public readonly record struct ColorStop(double Position, Color Color);

/// <summary>
/// Цветовая шкала значения C от 0 до 100: от 1 до 10 опорных точек.
/// Цвет между опорами — линейная смесь по каналам R, G, B; левее первой опоры — её цвет,
/// правее последней — цвет последней. Одна опора — сплошной цвет.
/// Шкала неизменяемая: любая правка возвращает новую шкалу, поэтому её безопасно передавать между потоками.
/// </summary>
public sealed class ColorScale
{
    public const int MinStops = 1;
    public const int MaxStops = 10;

    private readonly ColorStop[] _stops;

    /// <summary>Создаёт шкалу; опоры сортируются по значению C.</summary>
    public ColorScale(IEnumerable<ColorStop> stops)
    {
        _stops = stops.OrderBy(s => s.Position).ToArray();
        if (_stops.Length is < MinStops or > MaxStops)
            throw new ArgumentException($"У шкалы должно быть от {MinStops} до {MaxStops} опорных точек, а передано {_stops.Length}.", nameof(stops));
        foreach (var stop in _stops)
        {
            if (stop.Position is < 0 or > 100 || double.IsNaN(stop.Position))
                throw new ArgumentOutOfRangeException(nameof(stops), stop.Position, "Опорная точка шкалы должна быть от 0 до 100.");
        }
    }

    /// <summary>Опоры по возрастанию C.</summary>
    public IReadOnlyList<ColorStop> Stops => _stops;

    /// <summary>
    /// Шкала по умолчанию — радуга из 7 опор, равномерно от 0 до 100:
    /// красный, оранжевый, жёлтый, зелёный, голубой, синий, фиолетовый.
    /// </summary>
    public static ColorScale Rainbow { get; } = new(new[]
    {
        Color.FromRgb(0xFF, 0x00, 0x00),
        Color.FromRgb(0xFF, 0x80, 0x00),
        Color.FromRgb(0xFF, 0xFF, 0x00),
        Color.FromRgb(0x00, 0xC0, 0x00),
        Color.FromRgb(0x00, 0xC0, 0xFF),
        Color.FromRgb(0x00, 0x00, 0xFF),
        Color.FromRgb(0x8B, 0x00, 0xFF),
    }.Select((color, i) => new ColorStop(i * 100.0 / 6, color)));

    /// <summary>Цвет для значения C.</summary>
    public Color ColorAt(double c)
    {
        if (c <= _stops[0].Position)
            return _stops[0].Color;
        if (c >= _stops[^1].Position)
            return _stops[^1].Color;

        // Опор не больше 10 — простой перебор быстрее и понятнее двоичного поиска.
        var i = 1;
        while (_stops[i].Position < c)
            i++;
        var left = _stops[i - 1];
        var right = _stops[i];
        var span = right.Position - left.Position;
        var t = span > 0 ? (c - left.Position) / span : 1;
        return Color.FromRgb(Mix(left.Color.R, right.Color.R, t), Mix(left.Color.G, right.Color.G, t), Mix(left.Color.B, right.Color.B, t));
    }

    private static byte Mix(byte from, byte to, double t) => (byte)Math.Round(from + (to - from) * t);
}
