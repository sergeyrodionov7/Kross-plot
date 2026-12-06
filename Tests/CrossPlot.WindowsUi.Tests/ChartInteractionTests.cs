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
using CrossPlot.UiTestScenarios;
using Xunit;

namespace CrossPlot.WindowsUi.Tests;

[Collection(DesktopInputCollection.Name)]
public sealed class ChartInteractionTests
{
    private static readonly TimeSpan UiTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Загружает пять фиксированных точек, выделяет полигон мышью и сверяет все колонки
    /// двух оставшихся строк в правой панели, включая имя полигона.
    /// </summary>
    [Fact]
    [Trait("Scenario", "Polygon")]
    public void Полигон_оставляет_в_правой_панели_только_свои_точки()
    {
        // Arrange
        var expectedRows = PolygonSelectionScenario.ExpectedRows;
        using var automation = new UIA3Automation();
        using var app = LaunchWithFixture();

        try
        {
            var (window, title) = FindLoadedWindow(app, automation);
            window.Patterns.Window.Pattern.SetWindowVisualState(WindowVisualState.Maximized);
            window.Focus();
            var chart = FindById(window, "PointChart");
            var mode = FindById(window, "PolygonMode").AsToggleButton();
            var rowList = FindById(window, "PointRows");

            // Act
            mode.Click();
            WaitFor(() => mode.ToggleState == ToggleState.On, "Режим выделения полигона не включился.");
            var bounds = chart.BoundingRectangle;
            foreach (var (x, y) in PolygonSelectionScenario.Vertices)
                ClickAt(bounds, x, y);
            Keyboard.Press(VirtualKeyShort.ENTER);
            WaitFor(() => title.Name == PolygonSelectionScenario.SelectedTitle,
                "После замыкания полигона панель не показала две отобранные точки.");
            WaitFor(() => FindRows(rowList).Length == expectedRows.Count,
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

    /// <summary>Приближает график, меняя четыре крайние подписи в настоящем окне Windows.</summary>
    [Fact]
    [Trait("Scenario", "AxisZoom")]
    public void Приближение_через_крайние_значения_осей()
    {
        // Arrange
        using var automation = new UIA3Automation();
        using var app = LaunchWithFixture();
        try
        {
            var (window, _) = FindLoadedWindow(app, automation);
            window.Patterns.Window.Pattern.SetWindowVisualState(WindowVisualState.Maximized);
            window.Focus();
            var chart = FindById(window, "PointChart");

            // Act
            foreach (var (end, before, after) in AxisZoomScenario.Edits)
                EditAxisLabel(chart, end, before, after);

            // Assert
            foreach (var (end, _, after) in AxisZoomScenario.Edits)
                Assert.Equal(after, FindById(chart, $"Axis{end}").Name);
        }
        finally
        {
            app.Close();
        }
    }

    /// <summary>Открывает редактор щелчком по подписи, вводит число и ждёт перерисовки.</summary>
    private static void EditAxisLabel(AutomationElement chart, string end, string before, string after)
    {
        var label = FindById(chart, $"Axis{end}");
        WaitFor(() => label.Name == before && !label.BoundingRectangle.IsEmpty, $"Подпись {end} не появилась.");
        Mouse.Click(label.BoundingRectangle.Center());
        var editor = FindById(chart, "AxisEditor");
        WaitFor(() => editor.Properties.HasKeyboardFocus.ValueOrDefault, $"Редактор {end} не получил фокус.");
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Type(after);
        Keyboard.Press(VirtualKeyShort.ENTER);
        WaitFor(() => label.Name == after, $"Подпись {end} не обновилась до {after}.");
    }

    /// <summary>Открывает Cross-plot с общим CSV через штатный аргумент запуска.</summary>
    private static Application LaunchWithFixture()
    {
        var executable = FindBuiltApplication();
        var start = new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)! };
        start.ArgumentList.Add(PolygonSelectionScenario.CsvPath);
        return Application.Launch(start);
    }

    /// <summary>Возвращает окно и заголовок после появления пяти исходных точек.</summary>
    private static (Window Window, AutomationElement Title) FindLoadedWindow(Application app, UIA3Automation automation)
    {
        var window = app.GetMainWindow(automation, UiTimeout)
            ?? throw new InvalidOperationException("Главное окно Cross-plot не открылось.");
        var title = FindById(window, "PointPanelTitle");
        WaitFor(() => title.Name == PolygonSelectionScenario.InitialTitle, "Панель не показала пять исходных точек.");
        return (window, title);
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

        var configuration = typeof(ChartInteractionTests).Assembly
            .GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        var path = directory is null ? null
            : Path.Combine(directory.FullName, "bin", configuration, "net10.0", "Cross-plot.exe");
        return File.Exists(path) ? path!
            : throw new FileNotFoundException("Не удалось найти собранный Cross-plot.exe для Windows.", path);
    }
}

/// <summary>Сценарии с мышью и клавиатурой выполняются в выделенном для них рабочем столе по одному.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DesktopInputCollection
{
    public const string Name = "Ввод на рабочем столе Windows";
}
