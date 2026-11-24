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

    /// <summary>Проверяемый сценарий: Шаблон компилируется и сдвигает x на 1.</summary>
    [Fact]
    public async Task Шаблон_компилируется_и_сдвигает_x_на_1()
    {
        var script = Compile(PointScript.Template);

        var result = await script.RunAsync(new PlotPoint(1.5, 2, 40), CancellationToken.None);

        Assert.Equal(new PlotPoint(2.5, 2, 40), result);
    }

    /// <summary>Проверяемый сценарий: Доступны функции Math без приставки.</summary>
    [Fact]
    public async Task Доступны_функции_Math_без_приставки()
    {
        var script = Compile("return Point(Round(Sqrt(x), 3), Max(y, 0), Min(c * 2, 100));");

        var result = await script.RunAsync(new PlotPoint(2, -5, 70), CancellationToken.None);

        Assert.Equal(new PlotPoint(1.414, 0, 100), result);
    }

    /// <summary>Проверяемый сценарий: Ошибка компиляции с номером строки пользователя.</summary>
    [Fact]
    public void Ошибка_компиляции_с_номером_строки_пользователя()
    {
        var (script, errors) = PointScript.Compile("var k = 2;\nreturn Point(x * k, y, cc);");

        Assert.Null(script);
        var error = Assert.Single(errors);
        Assert.StartsWith("Строка 2:", error);
        Assert.Contains("cc", error);
    }

    /// <summary>Проверяемый сценарий: Исключение в скрипте понятная ошибка а не падение.</summary>
    [Fact]
    public async Task Исключение_в_скрипте_понятная_ошибка_а_не_падение()
    {
        var script = Compile("if (x > 1) throw new InvalidOperationException(\"слишком большой x\"); return Point(x, y, c);");

        Assert.Equal(new PlotPoint(1, 0, 0), await script.RunAsync(new PlotPoint(1, 0, 0), CancellationToken.None));
        var error = await Assert.ThrowsAsync<ScriptStepException>(() => script.RunAsync(new PlotPoint(5, 0, 0), CancellationToken.None));
        Assert.Contains("слишком большой x", error.Message);
    }

    /// <summary>Проверяемый сценарий: Бесконечный цикл останавливается по пределу времени.</summary>
    [Fact]
    public async Task Бесконечный_цикл_останавливается_по_пределу_времени()
    {
        var script = Compile("while (true) { x = x + 1; } return Point(x, y, c);", HangLimit);
        var watch = Stopwatch.StartNew();

        var error = await Assert.ThrowsAsync<ScriptTimeoutException>(() => script.RunAsync(new PlotPoint(0, 0, 0), CancellationToken.None));

        Assert.StartsWith("Шаг скрипта дольше", error.Message);
        Assert.InRange(watch.Elapsed, HangLimit, HangLimit + TimeSpan.FromSeconds(2));
    }

    /// <summary>Проверяемый сценарий: Бесконечный for и вложенный цикл тоже.</summary>
    [Fact]
    public async Task Бесконечный_for_и_вложенный_цикл_тоже()
    {
        var script = Compile("for (;;) { for (var i = 0; i < 10; i++) { y += i; } } return Point(x, y, c);", HangLimit);

        await Assert.ThrowsAsync<ScriptTimeoutException>(() => script.RunAsync(new PlotPoint(0, 0, 0), CancellationToken.None));
    }

    /// <summary>Проверяемый сценарий: Долгое ожидание без цикла бросается по пределу.</summary>
    [Fact]
    public async Task Долгое_ожидание_без_цикла_бросается_по_пределу()
    {
        var script = Compile("System.Threading.Thread.Sleep(3000); return Point(x, y, c);", HangLimit);
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<ScriptTimeoutException>(() => script.RunAsync(new PlotPoint(0, 0, 0), CancellationToken.None));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"ждали {watch.Elapsed}");
    }

    /// <summary>Проверяемый сценарий: Остановка пересчёта это отмена а не ошибка скрипта.</summary>
    [Fact]
    public async Task Остановка_пересчёта_это_отмена_а_не_ошибка_скрипта()
    {
        // «Стоп» нажимаем сразу после запуска шага, без таймера: таймер на загруженной машине (CI, два ядра)
        // опаздывал больше чем на 2 с, и вместо остановки срабатывал предел шага.
        var (script, _) = PointScript.Compile("while (true) { } return Point(x, y, c);");
        using var stop = new CancellationTokenSource();

        var run = script!.RunAsync(new PlotPoint(0, 0, 0), stop.Token);
        stop.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    /// <summary>Проверяемый сценарий: Неподходящий результат понятная ошибка.</summary>
    [Theory]
    [InlineData("return Point(double.NaN, y, c);", "не число")]
    public async Task Неподходящий_результат_понятная_ошибка(string code, string expected)
    {
        var script = Compile(code);

        var error = await Assert.ThrowsAsync<ScriptStepException>(() => script.RunAsync(new PlotPoint(0, 0, 50), CancellationToken.None));

        Assert.Contains(expected, error.Message);
    }

    /// <summary>Проверяемый сценарий: В каждый цикл вставляется проверка отмены.</summary>
    [Fact]
    public void В_каждый_цикл_вставляется_проверка_отмены()
    {
        var guarded = PointScript.InsertCancellationChecks("while (a) b(); do { c(); } while (d); foreach (var e in f) g();");

        Assert.Equal(3, guarded.Split("__ct.ThrowIfCancellationRequested();").Length - 1);
    }
}
