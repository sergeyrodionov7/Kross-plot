using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using Xunit;

namespace CrossPlot.WindowsUi.Tests;

public sealed class PolygonSelectionTests
{
    private static readonly TimeSpan UiTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Загружает пять фиксированных точек, выделяет полигон мышью и сверяет все колонки
    /// двух оставшихся строк в правой панели, включая имя полигона.
    /// </summary>
    [Fact]
    public void Полигон_оставляет_в_правой_панели_только_свои_точки()
    {
        // Arrange
        PointRow[] expectedRows = [new("2", "45", "55", "40", "A"), new("4", "58", "62", "65", "A")];
        var executable = FindBuiltApplication();
        var start = new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)! };
        // Используем штатный аргумент запуска с путём к CSV, чтобы подготовить данные без системного диалога.
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Fixtures", "PolygonSelection.csv"));
        using var automation = new UIA3Automation();
        using var app = Application.Launch(start);

        try
        {
            var window = app.GetMainWindow(automation, UiTimeout)
                ?? throw new InvalidOperationException("Главное окно Cross-plot не открылось.");
            window.Patterns.Window.Pattern.SetWindowVisualState(WindowVisualState.Maximized);
            window.Focus();
            var title = FindById(window, "PointPanelTitle");
            WaitFor(() => title.Name == "Все точки — 5 (полигонов нет)", "Панель не показала пять исходных точек.");
            var chart = FindById(window, "PointChart");
            var mode = FindById(window, "PolygonMode").AsToggleButton();
            var rowList = FindById(window, "PointRows");

            // Act
            mode.Click();
            WaitFor(() => mode.ToggleState == ToggleState.On, "Режим выделения полигона не включился.");
            var bounds = chart.BoundingRectangle;
            // Кликаем относительно графика, а не рабочего стола. Точки №2 и №4 лежат далеко
            // от границ прямоугольника, поэтому округление до пикселя не меняет ожидаемый выбор.
            ClickAt(bounds, 0.22, 0.20);
            ClickAt(bounds, 0.78, 0.20);
            ClickAt(bounds, 0.78, 0.62);
            ClickAt(bounds, 0.22, 0.62);
            Keyboard.Press(VirtualKeyShort.ENTER);
            WaitFor(() => title.Name == "Точки в полигонах — 2",
                "После замыкания полигона панель не показала две отобранные точки.");
            WaitFor(() => FindRows(rowList).Length == expectedRows.Length,
                "В правой панели не появились две строки UI Automation.");
            var actualRows = FindRows(rowList).Select(ReadRow).ToArray();

            // Assert
            // Сверяем отображаемый текст всех ячеек, включая номер исходной строки и имя полигона.
            Assert.Equal(expectedRows, actualRows);
            Thread.Sleep(TimeSpan.FromSeconds(5));
        }
        finally
        {
            app.Close();
        }
    }

    /// <summary>Переводит относительные координаты в экранные пиксели и щёлкает мышью.</summary>
    /// <param name="bounds">Границы графика в экранных координатах.</param>
    /// <param name="x">Доля ширины от левого края, от 0 до 1.</param>
    /// <param name="y">Доля высоты от верхнего края, от 0 до 1.</param>
    private static void ClickAt(Rectangle bounds, double x, double y)
    {
        var point = new Point(bounds.Left + (int)Math.Round(bounds.Width * x),
            bounds.Top + (int)Math.Round(bounds.Height * y));
        Mouse.Click(point);
    }

    /// <summary>Возвращает строки из дерева UI Automation, ограничивая поиск списком правой панели.</summary>
    private static AutomationElement[] FindRows(AutomationElement list) =>
        list.FindAllDescendants(list.ConditionFactory.ByAutomationId("PointRow"));

    /// <summary>
    /// Читает отображаемый текст пяти ячеек одной строки.
    /// Поиск ограничен строкой, потому что идентификаторы колонок повторяются.
    /// </summary>
    private static PointRow ReadRow(AutomationElement row) => new(
        FindById(row, "PointNumber").Name,
        FindById(row, "PointX").Name,
        FindById(row, "PointY").Name,
        FindById(row, "PointC").Name,
        FindById(row, "PointPolygon").Name);

    /// <summary>
    /// Ищет дочерний элемент по AutomationId и повторяет поиск, пока окно или список обновляется.
    /// При тайм-ауте сообщает, какой элемент не найден.
    /// </summary>
    private static AutomationElement FindById(AutomationElement parent, string id) =>
        Retry.WhileNull(() => parent.FindFirstDescendant(id), UiTimeout).Result
            ?? throw new InvalidOperationException($"UI Automation не нашла элемент «{id}».");

    /// <summary>
    /// Опрашивает интерфейс до наступления нужного состояния. При тайм-ауте сообщает, чего ждал тест.
    /// </summary>
    private static void WaitFor(Func<bool> condition, string message) =>
        Retry.WhileFalse(condition, UiTimeout, throwOnTimeout: true, timeoutMessage: message);

    /// <summary>
    /// Поднимается от каталога тестовой сборки до корня решения и находит Cross-plot.exe
    /// в той же конфигурации сборки, в которой собран тест.
    /// </summary>
    private static string FindBuiltApplication()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Cross-plot.slnx")))
            directory = directory.Parent;

        var configuration = typeof(PolygonSelectionTests).Assembly
            .GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        var path = directory is null ? null
            : Path.Combine(directory.FullName, "bin", configuration, "net10.0", "Cross-plot.exe");
        return File.Exists(path) ? path!
            : throw new FileNotFoundException("Не удалось найти собранный Cross-plot.exe для Windows.", path);
    }

    /// <summary>Отображаемые значения строки панели в порядке её колонок.</summary>
    private sealed record PointRow(string Number, string X, string Y, string C, string Polygon);
}
