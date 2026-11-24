using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;

namespace CrossPlot.Chart;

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
    /// <summary>Наименьшее число опор шкалы.</summary>
    public const int MinStops = 1;
    /// <summary>Наибольшее число опор шкалы.</summary>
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
        if (!double.IsFinite(c))
            throw new ArgumentOutOfRangeException(nameof(c), "C должно быть конечным числом.");
        if (c is < 0 or > 100)
            c = 0;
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

    /// <summary>Смешивает одну составляющую цвета (R, G или B): t = 0 — цвет «от», t = 1 — цвет «до», между ними — пропорционально.</summary>
    private static byte Mix(byte from, byte to, double t) => (byte)Math.Round(from + (to - from) * t);

    /// <summary>Можно ли добавить ещё одну опору (их не больше 10).</summary>
    public bool CanAdd => _stops.Length < MaxStops;

    /// <summary>Можно ли удалить опору: последнюю оставшуюся удалить нельзя.</summary>
    public bool CanRemove => _stops.Length > MinStops;

    /// <summary>
    /// Новая шкала с добавленной опорой. Возвращает и номер новой опоры в отсортированном списке.
    /// Если опор уже 10, бросает InvalidOperationException — проверяйте <see cref="CanAdd"/>.
    /// </summary>
    public (ColorScale Scale, int Index) WithAdded(ColorStop stop)
    {
        if (!CanAdd)
            throw new InvalidOperationException($"Не больше {MaxStops} опорных точек.");
        return Rebuild(_stops.Append(stop), stop);
    }

    /// <summary>Новая шкала, в которой опора номер <paramref name="index"/> сдвинута на значение C (обрезается до 0…100).</summary>
    public (ColorScale Scale, int Index) WithMoved(int index, double position)
    {
        var moved = _stops[index] with { Position = Math.Clamp(position, 0, 100) };
        return Rebuild(_stops.Where((_, i) => i != index).Append(moved), moved);
    }

    /// <summary>Новая шкала, в которой у опоры номер <paramref name="index"/> другой цвет.</summary>
    public ColorScale WithColor(int index, Color color)
    {
        var stops = (ColorStop[])_stops.Clone();
        stops[index] = stops[index] with { Color = color };
        return new ColorScale(stops);
    }

    /// <summary>Новая шкала без опоры номер <paramref name="index"/>. Последнюю опору удалить нельзя — проверяйте <see cref="CanRemove"/>.</summary>
    public ColorScale WithRemoved(int index)
    {
        if (!CanRemove)
            throw new InvalidOperationException("Последнюю опорную точку удалить нельзя: шкала станет пустой.");
        return new ColorScale(_stops.Where((_, i) => i != index));
    }

    /// <summary>Пересобирает шкалу и находит, под каким номером после сортировки оказалась опора <paramref name="tracked"/>.</summary>
    private static (ColorScale Scale, int Index) Rebuild(IEnumerable<ColorStop> stops, ColorStop tracked)
    {
        var scale = new ColorScale(stops);
        // Если у двух опор одинаковые значение и цвет, любая из них — «та самая».
        return (scale, Array.IndexOf(scale._stops, tracked));
    }
}
