using System;
using System.Globalization;
using Avalonia;
using Avalonia.Data;
using Avalonia.Media;

namespace KrossPlot.Chart;

/// <summary>Название какой оси правит пользователь.</summary>
public enum AxisTitle
{
    /// <summary>Ось X.</summary>
    X,
    /// <summary>Ось Y.</summary>
    Y,
}

/// <summary>
/// Названия осей, параллельные самим осям: название X — по центру под подписями оси X,
/// название Y — повёрнуто на 90° и стоит по центру слева от подписей оси Y (читается снизу вверх).
/// Щелчок по названию открывает поле ввода; пустое название возвращает исходное «X» или «Y».
/// </summary>
public partial class CrossPlot
{
    /// <summary>Название оси X по умолчанию (и после ввода пустого названия).</summary>
    public const string DefaultXTitle = "X";
    /// <summary>Название оси Y по умолчанию (и после ввода пустого названия).</summary>
    public const string DefaultYTitle = "Y";

    /// <summary>Самое длинное название; длиннее не принимается — оно бы не поместилось вдоль оси.</summary>
    public const int MaxTitleLength = 80;

    /// <summary>Название оси X. Привязка по умолчанию двусторонняя: пользователь правит его щелчком.</summary>
    public static readonly StyledProperty<string> XTitleProperty =
        AvaloniaProperty.Register<CrossPlot, string>(nameof(XTitle), DefaultXTitle, defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Название оси Y. Привязка по умолчанию двусторонняя.</summary>
    public static readonly StyledProperty<string> YTitleProperty =
        AvaloniaProperty.Register<CrossPlot, string>(nameof(YTitle), DefaultYTitle, defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Зазор между подписями делений и названием оси, px.</summary>
    private const double TitleGap = 6;

    /// <summary>Название оси X, например «Пористость, %».</summary>
    public string XTitle
    {
        get => GetValue(XTitleProperty);
        set => SetValue(XTitleProperty, value);
    }

    /// <summary>Название оси Y, например «Глубина, м».</summary>
    public string YTitle
    {
        get => GetValue(YTitleProperty);
        set => SetValue(YTitleProperty, value);
    }

    private Rect _xTitleArea;
    private Rect _yTitleArea;

    /// <summary>Где на экране название оси после последней отрисовки (для тестов).</summary>
    internal Rect EditableTitleArea(AxisTitle axis) => axis == AxisTitle.X ? _xTitleArea : _yTitleArea;

    /// <summary>
    /// Меняет название оси. Пробелы по краям убираются, пустое название возвращает исходное «X» / «Y».
    /// Возвращает текст ошибки для пользователя или null, если название применено.
    /// </summary>
    public string? TryApplyTitleEdit(AxisTitle axis, string text)
    {
        var title = text.Trim();
        if (title.Length > MaxTitleLength)
            return $"Название не длиннее {MaxTitleLength} символов";
        if (title.Length == 0)
            title = axis == AxisTitle.X ? DefaultXTitle : DefaultYTitle;

        if (axis == AxisTitle.X)
            XTitle = title;
        else
            YTitle = title;
        return null;
    }

    /// <summary>Высота строки названия — столько места оно занимает поперёк своей оси.</summary>
    private double TitleHeight => TitleText("X", double.PositiveInfinity).Height;

    /// <summary>Текст названия; не шире <paramref name="maxWidth"/> — длинное обрезается многоточием.</summary>
    private FormattedText TitleText(string title, double maxWidth)
    {
        var text = new FormattedText(title, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), FontSize + 1, Foreground)
        {
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        if (double.IsFinite(maxWidth))
            text.MaxTextWidth = Math.Max(10, maxWidth);
        return text;
    }

    /// <summary>Рисует оба названия и запоминает, где они лежат (по ним можно щёлкнуть).</summary>
    private void DrawAxisTitles(DrawingContext context, Rect bounds, Rect plot, double xLabelHeight)
    {
        // Название X: по центру под подписями делений оси X.
        var xText = TitleText(XTitle, plot.Width);
        var xTop = plot.Bottom + TickLength + LabelGap + xLabelHeight + TitleGap;
        var xLeft = plot.Center.X - xText.Width / 2;
        context.DrawText(xText, new Point(xLeft, xTop));
        _xTitleArea = new Rect(xLeft, xTop, xText.Width, xText.Height);

        // Название Y: повёрнуто на −90° (снизу вверх), центр — посередине высоты оси, у левого края контрола.
        var yText = TitleText(YTitle, plot.Height);
        var center = new Point(Padding + yText.Height / 2, plot.Center.Y);
        var rotate = Matrix.CreateTranslation(-yText.Width / 2, -yText.Height / 2)
                     * Matrix.CreateRotation(-Math.PI / 2)
                     * Matrix.CreateTranslation(center.X, center.Y);
        using (context.PushTransform(rotate))
            context.DrawText(yText, default);
        // После поворота ширина и высота меняются местами.
        _yTitleArea = new Rect(center.X - yText.Height / 2, center.Y - yText.Width / 2, yText.Height, yText.Width);
    }

    /// <summary>Добавляет названия осей к щёлкаемым подписям.</summary>
    private void RememberEditableTitles()
    {
        _editableLabels.Add(new EditableLabel(default, _xTitleArea, 0, AxisTitle.X));
        _editableLabels.Add(new EditableLabel(default, _yTitleArea, 0, AxisTitle.Y));
    }
}
