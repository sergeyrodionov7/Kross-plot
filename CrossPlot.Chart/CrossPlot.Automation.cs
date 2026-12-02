using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace CrossPlot.Chart;

public partial class CrossPlot
{
    private sealed class ChartAutomationPeer(CrossPlot chart) : ControlAutomationPeer(chart)
    {
        private readonly AxisLabelAutomationPeer[] _labels =
            Array.ConvertAll(Enum.GetValues<AxisEnd>(), end => new AxisLabelAutomationPeer(chart, end));

        protected override IReadOnlyList<AutomationPeer> GetChildrenCore() =>
            [.. base.GetChildrenCore() ?? [], .. _labels];
    }

    // Подписи рисуются на полотне. UI Automation получает их значения и области из последнего кадра.
    private sealed class AxisLabelAutomationPeer(CrossPlot chart, AxisEnd end) : ControlAutomationPeer(chart)
    {
        protected override string GetAutomationIdCore() => $"Axis{end}";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override bool IsKeyboardFocusableCore() => false;
        protected override bool HasKeyboardFocusCore() => false;
        protected override bool IsOffscreenCore() => chart.EditableLabelArea(end) is null || base.IsOffscreenCore();

        protected override string GetNameCore()
        {
            foreach (var label in chart._editableLabels)
                if (label.Title is null && label.End == end)
                    return label.Value.ToString("G", CultureInfo.CurrentCulture);
            return "";
        }

        protected override Rect GetBoundingRectangleCore()
        {
            var root = TopLevel.GetTopLevel(chart);
            return root is not null && chart.TransformToVisual(root) is { } transform
                && chart.EditableLabelArea(end) is { } area
                ? area.TransformToAABB(transform)
                : default;
        }

        protected override IReadOnlyList<AutomationPeer> GetChildrenCore() => [];
    }
}
