using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using CrossPlot.Services;
using CrossPlot.ViewModels;
using CrossPlot.Views;

namespace CrossPlot;

public partial class App : Application
{
    /// <summary>Загружает разметку приложения из App.axaml (стили, ресурсы).</summary>
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    /// Avalonia готова: создаём главное окно, журнал и модель представления, связываем их.
    /// Ключи запуска: «--нагрузка» — замер кадров в секунду, путь к CSV — сразу открыть файл.
    /// </summary>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            var log = new FileAppLog(FileAppLog.DefaultPath);
            var viewModel = new MainViewModel(new AvaloniaFileDialogService(window), new AvaloniaClipboardService(window), log: log);
            window.DataContext = viewModel;
            desktop.MainWindow = window;
            window.Closed += async (_, _) => await viewModel.DisposeAsync();

            // Компилятор скриптов прогреваем заранее, в фоне: первое «Пересчитать» не будет ждать 1–3 с.
            _ = CrossPlot.Services.Scripting.PointScript.WarmUpAsync();

            // Ключ «--нагрузка» — замер кадров в секунду под потоком изменений (T21); итог пишется в журнал.
            if (desktop.Args is [LoadRun.Switch, ..])
                window.Opened += (_, _) => _ = LoadRun.RunAsync(window, viewModel, log,
                    text => viewModel.Status = text, () => desktop.Shutdown());
            // Если при запуске передан путь к CSV, сразу открываем этот файл.
            else if (desktop.Args is [var path, ..])
                _ = viewModel.LoadFileAsync(path);
        }

        base.OnFrameworkInitializationCompleted();
    }
}