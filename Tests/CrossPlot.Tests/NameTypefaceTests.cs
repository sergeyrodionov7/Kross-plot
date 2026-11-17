using CrossPlot.Chart;
using SkiaSharp;

namespace CrossPlot.Tests;

/// <summary>Шрифт имён полигонов: кириллица читается и там, где в системном шрифте её нет (T22, US-8, сценарий 2).</summary>
public class NameTypefaceTests
{
    // Символ из области частного использования: его нет ни в одном обычном шрифте.
    private const string Missing = "";

    [Fact]
    public void Если_все_символы_есть_в_основном_шрифте_запасной_не_ищется()
    {
        var primary = SKTypeface.Default;
        var asked = false;

        var result = NameTypeface.For("AB P27", primary, _ => { asked = true; return null; });

        Assert.Same(primary, result);
        Assert.False(asked);
    }

    [Fact]
    public void Если_символа_нет_берётся_шрифт_в_котором_он_есть()
    {
        var primary = SKTypeface.Default;
        // Не освобождаем: Skia может отдать общий системный объект шрифта.
        var fallback = SKTypeface.FromFamilyName(null, SKFontStyle.Italic);
        int? askedFor = null;

        var result = NameTypeface.For("A" + Missing, primary, c => { askedFor = c; return fallback; });

        Assert.Same(fallback, result);
        Assert.Equal(0xE000, askedFor);
    }

    [Fact]
    public void Если_запасного_шрифта_нет_остаётся_основной()
    {
        var primary = SKTypeface.Default;

        var result = NameTypeface.For(Missing, primary, _ => null);

        Assert.Same(primary, result);
    }

    [Fact]
    public void Для_кириллического_имени_выбранный_шрифт_содержит_кириллицу()
    {
        var typeface = NameTypeface.For("Полигон Ж");

        Assert.True(typeface.ContainsGlyph('Ж'));
        Assert.True(typeface.ContainsGlyph('П'));
    }
}
