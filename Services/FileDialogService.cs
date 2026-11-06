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
}

/// <summary>Заглушка для визуального редактора XAML: ничего не открывает.</summary>
public sealed class NullFileDialogService : IFileDialogService
{
    public Task<Stream?> OpenCsvAsync() => Task.FromResult<Stream?>(null);
}
