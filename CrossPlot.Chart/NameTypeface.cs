using System.Collections.Concurrent;
using SkiaSharp;

namespace CrossPlot.Chart;

/// <summary>
/// Шрифт для подписей, которые рисуются напрямую через Skia (имена полигонов).
/// Системный шрифт по умолчанию на Linux бывает без кириллицы — тогда буквы превращаются в квадратики (US-8, сценарий 2).
/// Поэтому для текста, в котором есть символы, отсутствующие в основном шрифте, берём шрифт, где они есть.
/// </summary>
internal static class NameTypeface
{
    /// <summary>Основной шрифт — полужирный системный по умолчанию.</summary>
    private static readonly SKTypeface Primary = SKTypeface.FromFamilyName(null, SKFontStyle.Bold) ?? SKTypeface.Default;

    /// <summary>Найденные запасные шрифты по символу: поиск в системе дорогой, а рисуем каждый кадр.</summary>
    private static readonly ConcurrentDictionary<int, SKTypeface> Fallbacks = new();

    /// <summary>Шрифт, в котором есть все символы <paramref name="text"/>; если такого нет — основной.</summary>
    public static SKTypeface For(string text) => For(text, Primary, FindInSystem);

    /// <summary>То же с подменяемым поиском — для тестов.</summary>
    internal static SKTypeface For(string text, SKTypeface primary, System.Func<int, SKTypeface?> find)
    {
        var missing = FirstMissing(text, primary);
        if (missing is not { } codepoint)
            return primary;
        return find(codepoint) ?? primary;
    }

    /// <summary>Первый символ текста (кроме пробелов), которого нет в шрифте; null — шрифт рисует весь текст.</summary>
    private static int? FirstMissing(string text, SKTypeface typeface)
    {
        for (var i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
        {
            var codepoint = char.ConvertToUtf32(text, i);
            if (!char.IsWhiteSpace(text, i) && !typeface.ContainsGlyph(codepoint))
                return codepoint;
        }
        return null;
    }

    /// <summary>Ищет в системе шрифт с нужным символом и запоминает найденный, чтобы не искать снова.</summary>
    private static SKTypeface? FindInSystem(int codepoint) =>
        Fallbacks.TryGetValue(codepoint, out var cached)
            ? cached
            : SKFontManager.Default.MatchCharacter(null, SKFontStyle.Bold, null, codepoint) is { } found
                ? Fallbacks.GetOrAdd(codepoint, found)
                : null;
}
