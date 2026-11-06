using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace KrossPlot.Services;

/// <summary>Диалоги выбора файла спрятаны за интерфейсом, чтобы модели представления можно было тестировать без окна.</summary>
public interface IFileDialogService
{
    /// <summary>Просит пользователя выбрать CSV-файл; null, если диалог закрыли без выбора.</summary>
    Task<Stream?> OpenCsvAsync();

    /// <summary>Просит пользователя выбрать, куда сохранить CSV; поток для записи или null, если диалог закрыли.</summary>
    Task<Stream?> SaveCsvAsync();
}

public sealed class AvaloniaFileDialogService(TopLevel owner) : IFileDialogService
{
    private static readonly FilePickerFileType Csv = new("CSV (X;Y;C)") { Patterns = ["*.csv", "*.txt"] };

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
    public Task<Stream?> OpenCsvAsync() => Task.FromResult<Stream?>(null);

    public Task<Stream?> SaveCsvAsync() => Task.FromResult<Stream?>(null);
}
