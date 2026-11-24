using System;
using System.Threading;
using System.Threading.Tasks;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace CrossPlot.ViewModels;

/// <summary>Параметры и жизненный цикл одной независимой пакетной работы.</summary>
public sealed partial class JobSlot : ReactiveObject
{
    /// <summary>Задаёт подпись и начальную задержку работы; обновляет текст кнопки при запуске и остановке.</summary>
    public JobSlot(string title, string delayMs)
    {
        Title = title;
        DelayMs = delayMs;
        this.WhenAnyValue(x => x.IsRunning).Subscribe(_ => this.RaisePropertyChanged(nameof(ButtonText)));
    }

    internal CancellationTokenSource? Cancellation { get; set; }
    internal Task Completion { get; set; } = Task.CompletedTask;
    internal long RunId { get; set; }

    public string Title { get; }
    public string ButtonText => IsRunning ? "Стоп" : Title;

    [Reactive]
    public partial string DelayMs { get; set; }

    [Reactive]
    public partial string BatchCount { get; set; } = "10";

    [Reactive]
    public partial string BatchSize { get; set; } = "10";

    [Reactive]
    public partial bool IsRunning { get; set; }
}
