using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace CrossPlot.Services;

/// <summary>Буфер обмена за интерфейсом — чтобы модель представления проверялась без окна.</summary>
public interface IClipboardService
{
    /// <summary>Кладёт текст в буфер обмена.</summary>
    Task SetTextAsync(string text);
}

/// <summary>Настоящий буфер обмена системы — через окно Avalonia.</summary>
public sealed class AvaloniaClipboardService(TopLevel owner) : IClipboardService
{
    /// <summary>Кладёт текст в системный буфер; если у окна буфера нет (например, без графической среды), ничего не делает.</summary>
    public async Task SetTextAsync(string text)
    {
        if (owner.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text);
    }
}

/// <summary>Заглушка для визуального редактора и тестов: запоминает последний текст.</summary>
public sealed class MemoryClipboardService : IClipboardService
{
    public string? Text { get; private set; }

    /// <summary>Запоминает текст в свойстве Text вместо системного буфера.</summary>
    public Task SetTextAsync(string text)
    {
        Text = text;
        return Task.CompletedTask;
    }
}
