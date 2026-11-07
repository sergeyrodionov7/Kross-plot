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
            var viewModel = new MainViewModel(new AvaloniaFileDialogService(window), new AvaloniaClipboardService(window),
                log: new FileAppLog(FileAppLog.DefaultPath));
            window.DataContext = viewModel;
            desktop.MainWindow = window;

            // Компилятор скриптов прогреваем заранее, в фоне: первое «Пересчитать» не будет ждать 1–3 с.
            _ = KrossPlot.Services.Scripting.PointScript.WarmUpAsync();

            // Если при запуске передан путь к CSV, сразу открываем этот файл.
            if (desktop.Args is [var path, ..])
                _ = viewModel.LoadFileAsync(path);
        }

        base.OnFrameworkInitializationCompleted();
    }
}