using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CrossPlot.Headless.Tests;
using Xunit.v3;

[assembly: HeadlessFailureArtifacts]

namespace CrossPlot.Headless.Tests;

/// <summary>Сохраняет состояние окна при падении Headless-теста и затем закрывает его окна.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class HeadlessFailureArtifactsAttribute : BeforeAfterTestAttribute
{
    /// <summary>Запоминает окна, открытые текущим тестом, включая модальные.</summary>
    public override void Before(MethodInfo method, IXunitTest test)
    {
        if (!Dispatcher.UIThread.CheckAccess())
            return;

        var windows = new List<Window>();
        var subscription = Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            if (TestContext.Current.Test?.UniqueID == test.UniqueID)
                windows.Add(window);
        });

        TestContext.Current.KeyValueStorage[StorageKey(test)] = (windows, subscription);
    }

    /// <summary>Сохраняет диагностику до закрытия окон, пока их ещё можно отрисовать.</summary>
    public override void After(MethodInfo method, IXunitTest test)
    {
        var context = TestContext.Current;
        if (!context.KeyValueStorage.TryRemove(StorageKey(test), out var value) ||
            value is not ValueTuple<List<Window>, IDisposable> tracked)
            return;

        var (windows, subscription) = tracked;
        subscription.Dispose();
        try
        {
            if (context.TestState is { Result: TestResult.Failed } failure)
                SaveFailure(method, test, failure, windows.FindLast(window => window.IsVisible));
        }
        finally
        {
            // Сначала закрываем дочерние окна, затем их владельцев.
            foreach (var window in Enumerable.Reverse(windows))
                if (window.PlatformImpl is not null)
                    window.Close();
        }
    }

    /// <summary>Даёт каждому запуску теста отдельный ключ, в том числе для строк теории.</summary>
    private static string StorageKey(IXunitTest test) => $"{nameof(HeadlessFailureArtifactsAttribute)}:{test.UniqueID}";

    /// <summary>Записывает PNG и короткую причину падения рядом с ним и в вывод xUnit.</summary>
    private static void SaveFailure(MethodInfo method, IXunitTest test, TestResultState failure, Window? window)
    {
        var output = TestContext.Current.TestOutputHelper;
        var reason = failure.ExceptionMessages?.FirstOrDefault() ?? "Причина отсутствует в отчёте xUnit.";
        reason = string.Join(" ", reason.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(4));
        var comment = $"Тест: {test.TestDisplayName}{Environment.NewLine}Причина: {reason}";

        var directory = Path.Combine(AppContext.BaseDirectory, "TestResults", "HeadlessFailures");
        var fileBase = Path.Combine(directory, $"{method.Name}-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(directory);
            if (window is null)
            {
                comment += $"{Environment.NewLine}Скриншот недоступен: во время падения открытых окон нет.";
            }
            else
            {
                using var frame = window.CaptureRenderedFrame();
                if (frame is null)
                {
                    comment += $"{Environment.NewLine}Скриншот недоступен: Avalonia не вернула кадр.";
                }
                else
                {
                    frame.Save(fileBase + ".png", PngBitmapEncoderOptions.Default);
                    comment += $"{Environment.NewLine}Скриншот: {Path.GetFileName(fileBase)}.png";
                }
            }
        }
        catch (Exception error)
        {
            comment += $"{Environment.NewLine}Ошибка сохранения скриншота: {error.Message}";
        }

        try
        {
            File.WriteAllText(fileBase + ".txt", comment);
            comment += $"{Environment.NewLine}Файлы диагностики: {directory}";
        }
        catch (Exception error)
        {
            comment += $"{Environment.NewLine}Ошибка сохранения комментария: {error.Message}";
        }

        output?.WriteLine(comment);
    }
}
