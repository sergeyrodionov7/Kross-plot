using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace CrossPlot.Services;

/// <summary>Диалоги выбора файла спрятаны за интерфейсом, чтобы модели представления можно было тестировать без окна.</summary>
public interface IFileDialogService
{
    /// <summary>Спрашивает, можно ли остановить работы перед загрузкой. Закрытие диалога считается отказом.</summary>
    Task<bool> ConfirmStopJobsAsync() => Task.FromResult(false);

    /// <summary>Просит пользователя выбрать CSV-файл; null, если диалог закрыли без выбора.</summary>
    Task<Stream?> OpenCsvAsync();

    /// <summary>Просит пользователя выбрать, куда сохранить CSV; поток для записи или null, если диалог закрыли.</summary>
    Task<Stream?> SaveCsvAsync();
}

/// <summary>Настоящие диалоги выбора файла — через окно Avalonia.</summary>
public sealed class AvaloniaFileDialogService(Window owner) : IFileDialogService
{
    private static readonly FilePickerFileType Csv = new("CSV (X;Y;C)") { Patterns = ["*.csv", "*.txt"] };

    /// <summary>Открывает модальный диалог перед остановкой активных работ.</summary>
    public async Task<bool> ConfirmStopJobsAsync()
    {
        var stop = new Button { Content = "Остановить и открыть" };
        var cancel = new Button { Content = "Отмена", IsCancel = true };
        var dialog = new Window
        {
            Title = "Открыть CSV",
            Width = 400,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 16,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Добавление или удаление точек ещё идёт. Остановить работы, чтобы открыть CSV?",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { stop, cancel },
                    },
                },
            },
        };
        stop.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        return await dialog.ShowDialog<bool>(owner);
    }

    /// <summary>Показывает диалог «Открыть CSV»; возвращает поток для чтения выбранного файла или null.</summary>
    public async Task<Stream?> OpenCsvAsync()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Открыть CSV",
            AllowMultiple = false,
            FileTypeFilter = [Csv, FilePickerFileTypes.All],
        });
        return files.FirstOrDefault() is { } file ? await file.OpenReadAsync() : null;
    }

    /// <summary>Показывает диалог «Выгрузить точки в CSV» (имя по умолчанию points.csv); возвращает поток для записи или null.</summary>
    public async Task<Stream?> SaveCsvAsync()
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Выгрузить точки в CSV",
            SuggestedFileName = "points.csv",
            DefaultExtension = "csv",
            FileTypeChoices = [Csv],
        });
        return file is null ? null : await file.OpenWriteAsync();
    }
}

/// <summary>Заглушка для визуального редактора XAML: ничего не открывает.</summary>
public sealed class NullFileDialogService : IFileDialogService
{
    /// <summary>Как будто пользователь закрыл диалог без выбора.</summary>
    public Task<Stream?> OpenCsvAsync() => Task.FromResult<Stream?>(null);

    /// <summary>Как будто пользователь закрыл диалог без выбора.</summary>
    public Task<Stream?> SaveCsvAsync() => Task.FromResult<Stream?>(null);
}
