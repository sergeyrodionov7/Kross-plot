namespace CrossPlot.UiTestScenarios;

/// <summary>Общие данные, жест и ожидаемые строки для обоих тестов полигона.</summary>
internal static class PolygonSelectionScenario
{
    public const string InitialTitle = "Все точки — 5 (полигонов нет)";
    public const string SelectedTitle = "Точки в полигонах — 2";

    public static string CsvPath => Path.Combine(AppContext.BaseDirectory, "Fixtures", "PolygonSelection.csv");

    // Вершины заданы долями ширины и высоты контрола. Выбранные точки лежат вдали от границы.
    public static IReadOnlyList<(double X, double Y)> Vertices { get; } =
        [(0.22, 0.20), (0.78, 0.20), (0.78, 0.62), (0.22, 0.62)];

    public static IReadOnlyList<PointRow> ExpectedRows { get; } =
        [new("2", "45", "55", "40", "A"), new("4", "58", "62", "65", "A")];
}

/// <summary>Одинаковые крайние значения для обоих тестов приближения.</summary>
internal static class AxisZoomScenario
{
    public static IReadOnlyList<(string End, string Before, string After)> Edits { get; } =
        [("XMin", "0", "20"), ("XMax", "100", "80"), ("YMin", "0", "25"), ("YMax", "100", "75")];
}

/// <summary>Текст пяти ячеек в порядке отображения.</summary>
internal sealed record PointRow(string Number, string X, string Y, string C, string Polygon);
