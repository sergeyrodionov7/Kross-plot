using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace CrossPlot.Chart;

/// <summary>Какую крайнюю подпись правит пользователь: ось и край (начало или конец).</summary>
public enum AxisEnd
{
    /// <summary>Начало оси X.</summary>
    XMin,
    /// <summary>Конец оси X.</summary>
    XMax,
    /// <summary>Начало оси Y.</summary>
    YMin,
    /// <summary>Конец оси Y.</summary>
    YMax,
}

/// <summary>
/// Ввод крайней подписи оси (T7, US-3, сценарий 2) и названия оси: щелчок по первой или последней подписи
/// или по названию открывает поле ввода на её месте. Enter — применить, Esc или уход фокуса — отменить.
/// Крайняя подпись меняет диапазон только этой оси; размер графика при этом не меняется.
/// </summary>
public partial class CrossPlot
{
    /// <summary>
    /// Подпись, которую можно править: крайнее деление (какой край, значение) или название оси (<paramref name="Title"/> задан).
    /// </summary>
    private readonly record struct EditableLabel(AxisEnd End, Rect Area, double Value, AxisTitle? Title = null);

    private readonly List<EditableLabel> _editableLabels = [];
    private readonly TextBox _editor;
    private EditableLabel? _editing;

    /// <summary>Пустой график: оси подбираются по данным, режим — обычный.</summary>
    public CrossPlot()
    {
        _editor = new TextBox
        {
            IsVisible = false,
            MinWidth = 70,
            Padding = new Thickness(4, 2),
            FontSize = 12,
        };
        AutomationProperties.SetAutomationId(_editor, "AxisEditor");
        _editor.KeyDown += OnEditorKeyDown;
        _editor.LostFocus += (_, _) => CancelEdit();
        // Поле и панель полигона — дочерние элементы контрола: рисуются поверх графика и получают ввод.
        VisualChildren.Add(_editor);
        LogicalChildren.Add(_editor);
        _draftBar = CreateDraftBar();
        VisualChildren.Add(_draftBar);
        LogicalChildren.Add(_draftBar);
    }

    /// <summary>Измеряет дочерние элементы (поле ввода подписи и панель полигона). Сам график своего размера не просит.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        _editor.Measure(Size.Infinity);
        _draftBar.Measure(Size.Infinity);
        // Своего «желаемого» размера у графика нет: он занимает всё место, которое ему дали.
        return default;
    }

    /// <summary>
    /// Применяет введённое значение к краю оси. Возвращает текст ошибки для пользователя или null, если всё применено.
    /// Открыт для тестов и для привязки к своему интерфейсу ввода.
    /// </summary>
    public string? TryApplyAxisEdit(AxisEnd end, string text)
    {
        if (!AxisRange.TryParseValue(text, out var value))
            return "Введите число, например 12,5";

        var (shownX, shownY) = AxesFor(DisplayPoints, XRange, YRange);
        var isX = end is AxisEnd.XMin or AxisEnd.XMax;
        var shown = isX ? shownX : shownY;
        var (min, max) = end is AxisEnd.XMin or AxisEnd.YMin ? (value, shown.Max) : (shown.Min, value);
        if (min >= max)
            return end is AxisEnd.XMin or AxisEnd.YMin
                ? "Начало оси должно быть меньше конца"
                : "Конец оси должен быть больше начала";

        // Вторая ось не трогается: если она подбиралась по данным, так и остаётся.
        if (isX)
            XRange = new AxisRange(min, max);
        else
            YRange = new AxisRange(min, max);
        return null;
    }

    /// <summary>Запоминает, где на экране первая и последняя подписи каждой оси (их можно щёлкнуть).</summary>
    private void RememberEditableLabels(Rect plot, AxisMap map,
        (double Value, FormattedText Text)[] xLabels, (double Value, FormattedText Text)[] yLabels)
    {
        _editableLabels.Clear();
        if (xLabels.Length < 2 || yLabels.Length < 2)
            return;

        // Возвращает экранный прямоугольник подписи X для обработки щелчка по ней.
        Rect XArea((double Value, FormattedText Text) label)
        {
            var x = map.ToScreenX(label.Value);
            return new Rect(x - label.Text.Width / 2, plot.Bottom + TickLength + LabelGap, label.Text.Width, label.Text.Height);
        }

        // Возвращает экранный прямоугольник подписи Y с учётом её ширины и положения деления.
        Rect YArea((double Value, FormattedText Text) label)
        {
            var y = map.ToScreenY(label.Value);
            return new Rect(plot.Left - TickLength - LabelGap - label.Text.Width, y - label.Text.Height / 2, label.Text.Width, label.Text.Height);
        }

        _editableLabels.Add(new EditableLabel(AxisEnd.XMin, XArea(xLabels[0]), xLabels[0].Value));
        _editableLabels.Add(new EditableLabel(AxisEnd.XMax, XArea(xLabels[^1]), xLabels[^1].Value));
        _editableLabels.Add(new EditableLabel(AxisEnd.YMin, YArea(yLabels[0]), yLabels[0].Value));
        _editableLabels.Add(new EditableLabel(AxisEnd.YMax, YArea(yLabels[^1]), yLabels[^1].Value));
    }

    /// <summary>Где на экране крайняя подпись оси (после последней отрисовки); null — график ещё не рисовался.</summary>
    internal Rect? EditableLabelArea(AxisEnd end)
    {
        foreach (var label in _editableLabels)
        {
            if (label.Title is null && label.End == end)
                return label.Area;
        }
        return null;
    }

    /// <summary>Открыто ли сейчас поле ввода подписи.</summary>
    internal bool IsEditingAxis => _editing is not null;

    /// <summary>Какая подпись (крайнее деление или название оси) под точкой экрана; null — никакой.</summary>
    private EditableLabel? LabelAt(Point p)
    {
        foreach (var label in _editableLabels)
        {
            // Подпись маленькая — даём попасть по ней с запасом в 4 px.
            if (label.Area.Inflate(4).Contains(p))
                return label;
        }
        return null;
    }

    /// <summary>Щелчок по крайней подписи: открыть поле ввода. true — щелчок обработан здесь.</summary>
    private bool TryBeginAxisEdit(Point p)
    {
        if (_editing is not null || LabelAt(p) is not { } label)
            return false;
        BeginEdit(label);
        return true;
    }

    /// <summary>Открывает поле ввода на месте подписи: подставляет её текущее значение, выделяет его и ставит фокус.</summary>
    private void BeginEdit(EditableLabel label)
    {
        _editing = label;
        _editor.Text = label.Title switch
        {
            AxisTitle.X => XTitle,
            AxisTitle.Y => YTitle,
            _ => label.Value.ToString("G", CultureInfo.CurrentCulture),
        };
        _editor.BorderBrush = null;
        ToolTip.SetTip(_editor, "Enter — применить, Esc — отменить");
        _editor.IsVisible = true;
        InvalidateArrange();
        _editor.Focus();
        _editor.SelectAll();
    }

    /// <summary>
    /// Клавиши в поле ввода: Esc — закрыть без изменений, Enter — применить.
    /// Если значение не подошло, поле остаётся открытым, обводится красным, а подсказка объясняет ошибку.
    /// </summary>
    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (_editing is not { } label)
            return;

        if (e.Key == Key.Escape)
        {
            CancelEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            var error = label.Title is { } title
                ? TryApplyTitleEdit(title, _editor.Text ?? "")
                : TryApplyAxisEdit(label.End, _editor.Text ?? "");
            if (error is null)
            {
                CancelEdit();
            }
            else
            {
                // Ошибку показываем у самого поля и не закрываем его: пользователь исправит и нажмёт Enter снова.
                _editor.BorderBrush = Brushes.Red;
                ToolTip.SetTip(_editor, error);
                ToolTip.SetIsOpen(_editor, true);
            }
            e.Handled = true;
        }
    }

    /// <summary>Закрывает поле ввода, ничего не меняя. Вызывается и после успешного Enter — значение к тому времени уже применено.</summary>
    private void CancelEdit()
    {
        if (_editing is null)
            return;
        _editing = null;
        ToolTip.SetIsOpen(_editor, false);
        _editor.IsVisible = false;
        InvalidateArrange();
    }

    /// <summary>Поле ввода встаёт по центру подписи, которую правят.</summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_editing is { } label)
        {
            var size = _editor.DesiredSize;
            // Для названия поле пошире: в нём обычно слова, а не число.
            var width = System.Math.Max(size.Width, System.Math.Max(label.Area.Width, label.Area.Height) + 24);
            if (label.Title is not null)
                width = System.Math.Max(width, 200);
            var x = System.Math.Clamp(label.Area.Center.X - width / 2, 0, System.Math.Max(0, finalSize.Width - width));
            var y = System.Math.Clamp(label.Area.Center.Y - size.Height / 2, 0, System.Math.Max(0, finalSize.Height - size.Height));
            _editor.Arrange(new Rect(x, y, width, size.Height));
        }
        else
        {
            _editor.Arrange(default);
        }

        // Панель «Замкнуть / Отменить» — в левом верхнем углу области графика.
        var corner = _map is { } map ? map.Plot.TopLeft + new Point(8, 8) : new Point(8, 8);
        _draftBar.Arrange(_draftBar.IsVisible ? new Rect(corner, _draftBar.DesiredSize) : default);
        return finalSize;
    }
}
