using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace KrossPlot.Services;

/// <summary>Буфер обмена за интерфейсом — чтобы модель представления проверялась без окна.</summary>
public interface IClipboardService
{
    Task SetTextAsync(string text);
}

public sealed class AvaloniaClipboardService(TopLevel owner) : IClipboardService
{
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

    public Task SetTextAsync(string text)
    {
        Text = text;
        return Task.CompletedTask;
    }
}
