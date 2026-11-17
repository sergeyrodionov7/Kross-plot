using System;
using System.Reactive.Disposables;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace KrossPlot.ViewModels;

/// <summary>
/// Слот одной работы над точками (T29, US-9): «Пересчитать», «Добавить» или «Удалить».
/// У каждого слота своя задержка, своё состояние «идёт» и своя подписка: слоты не мешают друг другу.
/// Пока работа идёт, её кнопка превращается в «Стоп» этой работы (В-30), второй запуск той же работы невозможен (В-32).
/// </summary>
public sealed partial class JobSlot : ReactiveObject
{
    /// <summary>Слот с названием работы и задержкой по умолчанию; текст кнопки следует за состоянием «идёт».</summary>
    public JobSlot(string title, string delayMs)
    {
        Title = title;
        DelayMs = delayMs;
        this.WhenAnyValue(x => x.IsRunning).Subscribe(_ => this.RaisePropertyChanged(nameof(ButtonText)));
    }

    /// <summary>Подписка на идущую работу; новая работа или «Стоп» закрывают прежнюю.</summary>
    internal SerialDisposable Job { get; } = new();

    /// <summary>Номер запуска: события старого запуска, пришедшие после его остановки, отбрасываются.</summary>
    internal int Generation { get; set; }

    /// <summary>Название работы на кнопке, пока она не идёт.</summary>
    public string Title { get; }

    /// <summary>Задержка между шагами этой работы, мс — своя у каждой кнопки.</summary>
    [Reactive]
    public partial string DelayMs { get; set; }

    /// <summary>Идёт ли сейчас эта работа.</summary>
    [Reactive]
    public partial bool IsRunning { get; set; }

    /// <summary>Текст кнопки: название работы или «Стоп», пока она идёт.</summary>
    public string ButtonText => IsRunning ? "Стоп" : Title;

    /// <summary>Останавливает работу этого слота: отписка отменяет её шаг, запоздалые события отбрасываются.</summary>
    internal void Stop()
    {
        Generation++;
        Job.Disposable = null;
        IsRunning = false;
    }
}
