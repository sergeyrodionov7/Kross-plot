using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(KrossPlot.Tests.TestApp))]

namespace KrossPlot.Tests;

/// <summary>
/// Запуск Avalonia без окна для тестов с атрибутом [AvaloniaFact]: настоящая тема и отрисовка Skia,
/// но экрана нет — щелчки и нажатия клавиш подаются из теста.
/// </summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
