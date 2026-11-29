using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(CrossPlot.Headless.Tests.TestApp))]

namespace CrossPlot.Headless.Tests;

/// <summary>
/// Запуск Avalonia без окна для тестов с атрибутом [AvaloniaFact]: настоящая тема и отрисовка Skia,
/// но экрана нет — щелчки и нажатия клавиш подаются из теста.
/// </summary>
public static class TestApp
{
    /// <summary>Настройка Avalonia для тестов: приложение то же, отрисовка Skia, вместо экрана — безоконная платформа.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
