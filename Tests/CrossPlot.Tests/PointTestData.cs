using System.Collections.Concurrent;
using CrossPlot.Chart;

namespace CrossPlot.Tests;

internal static class PointTestData
{
    /// <summary>Подключает тестовый список как новый конкурентный источник с ключами по индексам; модель сама публикует его снимок.</summary>
    public static void SetPoints(this CrossPlotModel model, IReadOnlyList<PlotPoint> points) =>
        model.Source = new ConcurrentDictionary<long, PlotPoint>(
            points.Select((point, index) => new KeyValuePair<long, PlotPoint>(index, point)));
}
