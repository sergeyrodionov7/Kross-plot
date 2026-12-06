using System.Diagnostics;
using CrossPlot.Chart;
using CrossPlot.Services.Scripting;

namespace CrossPlot.Tests;

/// <summary>Скрипт пересчёта точки на C# (задача T12, история US-5, сценарий 3).</summary>
[Collection(RealTimeCollection.Name)]
public class PointScriptTests
{
    /// <summary>Короткий предел — только для тестов зависаний, чтобы они шли быстро.</summary>
    private static readonly TimeSpan HangLimit = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Скрипт с обычным пределом (2 с). Первый запуск скомпилированного скрипта — JIT и загрузка сборок —
    /// на медленной машине CI шёл дольше 0,3 с, и тест функций Math падал по пределу, хотя проверял не его.
    /// </summary>
    private static PointScript Compile(string code) => Compile(code, PointScript.DefaultStepLimit);

    /// <summary>Компилирует скрипт с заданным пределом шага и проверяет, что ошибок компиляции нет.</summary>
    private static PointScript Compile(string code, TimeSpan limit)
    {
        var (script, errors) = PointScript.Compile(code, limit);
        Assert.Empty(errors);
        return script!;
    }

    [Fact]
    public async Task Шаблон_компилируется_и_сдвигает_x_на_1()
    {
        // Arrange
        var script = Compile(PointScript.Template);

        // Act
        var result = await script.RunAsync(new PlotPoint(1.5, 2, 40), CancellationToken.None);

        // Assert
        Assert.Equal(new PlotPoint(2.5, 2, 40), result);
    }

    [Fact]
    public async Task Доступны_функции_Math_без_приставки()
    {
        // Arrange
        var script = Compile("return Point(Round(Sqrt(x), 3), Max(y, 0), Min(c * 2, 100));");

        // Act
        var result = await script.RunAsync(new PlotPoint(2, -5, 70), CancellationToken.None);

        // Assert
        Assert.Equal(new PlotPoint(1.414, 0, 100), result);
    }

    [Fact]
    public void Ошибка_компиляции_с_номером_строки_пользователя()
    {
        // Arrange
        var code = "var k = 2;\nreturn Point(x * k, y, cc);";

        // Act
        var (script, errors) = PointScript.Compile(code);

        // Assert
        Assert.Null(script);
        var error = Assert.Single(errors);
        Assert.StartsWith("Строка 2:", error);
        Assert.Contains("cc", error);
    }

    [Fact]
    public async Task Исключение_в_скрипте_понятная_ошибка_а_не_падение()
    {
        // Arrange
        var script = Compile("if (x > 1) throw new InvalidOperationException(\"слишком большой x\"); return Point(x, y, c);");

        // Act
        var firstPoint = await script.RunAsync(new PlotPoint(1, 0, 0), CancellationToken.None);
        var exception = await Record.ExceptionAsync(() => script.RunAsync(new PlotPoint(5, 0, 0), CancellationToken.None));

        // Assert
        Assert.Equal(new PlotPoint(1, 0, 0), firstPoint);
        var error = Assert.IsType<ScriptStepException>(exception);
        Assert.Contains("слишком большой x", error.Message);
    }

    [Fact]
    public async Task Бесконечный_цикл_останавливается_по_пределу_времени()
    {
        // Arrange
        var script = Compile("while (true) { x = x + 1; } return Point(x, y, c);", HangLimit);
        var watch = Stopwatch.StartNew();

        // Act
        var exception = await Record.ExceptionAsync(() => script.RunAsync(new PlotPoint(0, 0, 0), CancellationToken.None));

        // Assert
        var error = Assert.IsType<ScriptTimeoutException>(exception);

        Assert.StartsWith("Шаг скрипта дольше", error.Message);
        Assert.InRange(watch.Elapsed, HangLimit, HangLimit + TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Бесконечный_for_и_вложенный_цикл_тоже()
    {
        // Arrange
        var script = Compile("for (;;) { for (var i = 0; i < 10; i++) { y += i; } } return Point(x, y, c);", HangLimit);

        // Act
        var error = await Record.ExceptionAsync(() => script.RunAsync(new PlotPoint(0, 0, 0), CancellationToken.None));

        // Assert
        Assert.IsType<ScriptTimeoutException>(error);
    }

    [Fact]
    public async Task Долгое_ожидание_без_цикла_бросается_по_пределу()
    {
        // Arrange
        var script = Compile("System.Threading.Thread.Sleep(3000); return Point(x, y, c);", HangLimit);
        var watch = Stopwatch.StartNew();

        // Act
        var error = await Record.ExceptionAsync(() => script.RunAsync(new PlotPoint(0, 0, 0), CancellationToken.None));

        // Assert
        Assert.IsType<ScriptTimeoutException>(error);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"ждали {watch.Elapsed}");
    }

    [Fact]
    public async Task Остановка_пересчёта_это_отмена_а_не_ошибка_скрипта()
    {
        // Arrange
        // «Стоп» нажимаем сразу после запуска шага, без таймера: таймер на загруженной машине (CI, два ядра)
        // опаздывал больше чем на 2 с, и вместо остановки срабатывал предел шага.
        var (script, _) = PointScript.Compile("while (true) { } return Point(x, y, c);");
        using var stop = new CancellationTokenSource();

        // Act
        var run = script!.RunAsync(new PlotPoint(0, 0, 0), stop.Token);
        stop.Cancel();
        var exception = await Record.ExceptionAsync(() => run);

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
    }

    [Theory]
    [InlineData("return Point(double.NaN, y, c);", "не число")]
    public async Task Неподходящий_результат_понятная_ошибка(string code, string expected)
    {
        // Arrange
        var script = Compile(code);

        // Act
        var exception = await Record.ExceptionAsync(() => script.RunAsync(new PlotPoint(0, 0, 50), CancellationToken.None));

        // Assert
        var error = Assert.IsType<ScriptStepException>(exception);

        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public void В_каждый_цикл_вставляется_проверка_отмены()
    {
        // Arrange
        var code = "while (a) b(); do { c(); } while (d); foreach (var e in f) g();";

        // Act
        var guarded = PointScript.InsertCancellationChecks(code);

        // Assert
        Assert.Equal(3, guarded.Split("__ct.ThrowIfCancellationRequested();").Length - 1);
    }
}
