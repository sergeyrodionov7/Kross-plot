using Avalonia;
using ReactiveUI.Avalonia;
using System;

namespace CrossPlot;

sealed class Program
{
    // Точка входа. До вызова AppMain нельзя трогать Avalonia, сторонние библиотеки
    // и код, которому нужен SynchronizationContext: они ещё не инициализированы.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    // Настройка Avalonia. Не удалять: её же использует визуальный редактор.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            // ReactiveUI: главный поток — диспетчер Avalonia, привязки и команды работают в UI-потоке.
            .UseReactiveUI(_ => { })
            .LogToTrace();
}
