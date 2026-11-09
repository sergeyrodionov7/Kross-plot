using System.Collections.Generic;
using Avalonia.Media;

namespace KrossPlot.Chart;

/// <summary>Палитра из 16 цветов (2 ряда по 8): для опор шкалы и для полигонов.</summary>
public static class ChartPalette
{
    /// <summary>Цвета для полигонов и опор шкалы — различимые между собой и на белом фоне.</summary>
    public static IReadOnlyList<Color> Colors { get; } =
    [
        Color.Parse("#FF0000"), Color.Parse("#FF8000"), Color.Parse("#FFFF00"), Color.Parse("#80FF00"),
        Color.Parse("#00C000"), Color.Parse("#00A080"), Color.Parse("#00C0FF"), Color.Parse("#0080FF"),
        Color.Parse("#0000FF"), Color.Parse("#4B0082"), Color.Parse("#8B00FF"), Color.Parse("#FF00FF"),
        Color.Parse("#FF80C0"), Color.Parse("#8B4513"), Color.Parse("#808080"), Color.Parse("#000000"),
    ];
}
