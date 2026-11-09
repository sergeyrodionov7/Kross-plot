using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using KrossPlot.Services;
using KrossPlot.ViewModels;
using KrossPlot.Views;

namespace KrossPlot;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            var log = new FileAppLog(FileAppLog.DefaultPath);
            var viewModel = new MainViewModel(new AvaloniaFileDialogService(window), new AvaloniaClipboardService(window), log: log);
            window.DataContext = viewModel;
            desktop.MainWindow = window;

            // Компилятор скриптов прогреваем заранее, в фоне: первое «Пересчитать» не будет ждать 1–3 с.
            _ = KrossPlot.Services.Scripting.PointScript.WarmUpAsync();

            // Ключ «--нагрузка» — замер кадров в секунду под потоком изменений (T21); итог пишется в журнал.
            if (desktop.Args is [LoadRun.Switch, ..])
                window.Opened += (_, _) => _ = LoadRun.RunAsync(window, viewModel.Chart, log,
                    text => viewModel.Status = text, () => desktop.Shutdown());
            // Если при запуске передан путь к CSV, сразу открываем этот файл.
            else if (desktop.Args is [var path, ..])
                _ = viewModel.LoadFileAsync(path);
        }

        base.OnFrameworkInitializationCompleted();
    }
}