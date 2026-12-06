using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CrossPlot.Chart;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using RxVoid = ReactiveUI.Primitives.RxVoid;

namespace CrossPlot.ViewModels;

public partial class MainViewModel
{
    public JobSlot AddSlot { get; } = new("Добавить", "300");
    public JobSlot RemoveSlot { get; } = new("Удалить", "1000");

    [Reactive]
    public partial string AddXFrom { get; set; } = "0";
    [Reactive]
    public partial string AddXTo { get; set; } = "100";
    [Reactive]
    public partial string AddYFrom { get; set; } = "0";
    [Reactive]
    public partial string AddYTo { get; set; } = "100";

    public ReactiveCommand<RxVoid, RxVoid> AddCommand { get; private set; } = null!;
    public ReactiveCommand<RxVoid, RxVoid> RemoveCommand { get; private set; } = null!;

    /// <summary>Связывает две кнопки с запуском и остановкой их работ.</summary>
    private void CreateJobCommands()
    {
        AddCommand = ReactiveCommand.CreateFromTask(() => ToggleJobAsync(AddSlot));
        RemoveCommand = ReactiveCommand.CreateFromTask(() => ToggleJobAsync(RemoveSlot));
    }

    /// <summary>Повторное нажатие останавливает только эту работу. Каждый запуск запоминает свои настройки.</summary>
    private async Task ToggleJobAsync(JobSlot slot)
    {
        if (slot.IsRunning)
        {
            slot.Cancellation?.Cancel();
            await slot.Completion;
            return;
        }

        if (_disposed || _loadingCsv || !TrySettings(slot, out var count, out var size, out var delay))
            return;

        var x = default(AxisRange);
        var y = default(AxisRange);
        if (slot == AddSlot &&
            (!TryRange(AddXFrom, AddXTo, "X", out x) || !TryRange(AddYFrom, AddYTo, "Y", out y)))
            return;

        var cancellation = new CancellationTokenSource();
        slot.Cancellation = cancellation;
        slot.IsRunning = true;
        slot.Completion = RunJobAsync(slot, count, size, delay, x, y, cancellation);
    }

    /// <summary>Обе работы ждут между пакетами независимо. Пакеты меняют ObservableCollection по очереди в UI.</summary>
    private async Task RunJobAsync(JobSlot slot, int count, int size, TimeSpan delay,
        AxisRange x, AxisRange y, CancellationTokenSource cancellation)
    {
        var points = Chart.Points;
        var adding = slot == AddSlot;
        var token = cancellation.Token;

        try
        {
            ReportJob(slot, $"запуск, N={count}, M={size}, задержка {delay.TotalMilliseconds} мс");
            for (var batch = 1; batch <= count; batch++)
            {
                token.ThrowIfCancellationRequested();

                var available = adding ? CrossPlotModel.MaxPoints - points.Count : points.Count;
                var applied = Math.Min(size, available);
                // Каждое Add или RemoveAt само уведомляет график. Блокировки и ручная публикация не нужны.
                for (var index = 0; index < applied; index++)
                {
                    if (adding)
                    {
                        var tx = Random.Shared.NextDouble();
                        var ty = Random.Shared.NextDouble();
                        points.Add(new PlotPoint(x.Min * (1 - tx) + x.Max * tx,
                            y.Min * (1 - ty) + y.Max * ty, Random.Shared.NextDouble() * 100));
                    }
                    else
                    {
                        points.RemoveAt(Random.Shared.Next(points.Count));
                    }
                }

                if (applied > 0)
                    ReportJob(slot, $"пакет {batch}/{count}, точек {applied}");

                if (adding ? points.Count >= CrossPlotModel.MaxPoints : points.Count == 0)
                {
                    ReportJob(slot, adding ? "достигнут предел 30 000 точек" : "точек не осталось");
                    return;
                }

                if (batch < count)
                {
                    if (delay > TimeSpan.Zero)
                        await Task.Delay(delay, token);
                    else
                        // Даже при нулевой задержке даём окну обработать ввод и перерисовку.
                        await Dispatcher.Yield(DispatcherPriority.Background);
                }
            }

            ReportJob(slot, "готово");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            ReportJob(slot, "остановлено");
        }
        catch (Exception ex)
        {
            Status = $"{slot.Title}: {ex.Message}";
            _log.Error(Status);
        }
        finally
        {
            slot.Cancellation = null;
            slot.IsRunning = false;
            cancellation.Dispose();
        }
    }

    /// <summary>Используется при замене точек и закрытии окна. Каждая работа освобождает свой токен сама.</summary>
    internal async Task StopJobsAsync()
    {
        AddSlot.Cancellation?.Cancel();
        RemoveSlot.Cancellation?.Cancel();
        await Task.WhenAll(AddSlot.Completion, RemoveSlot.Completion);
    }

    /// <summary>Показывает ход работы в окне и журнале.</summary>
    private void ReportJob(JobSlot slot, string message)
    {
        Status = $"{slot.Title}: {message}";
        _log.Info(Status);
    }

    /// <summary>Читает параметры пакетов перед запуском и показывает причину ошибки ввода.</summary>
    private bool TrySettings(JobSlot slot, out int count, out int size, out TimeSpan delay)
    {
        delay = default;
        size = 0;
        if (!int.TryParse(slot.BatchCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out count) ||
            count is < 1 or > 30_000 ||
            !int.TryParse(slot.BatchSize, NumberStyles.Integer, CultureInfo.InvariantCulture, out size) ||
            size is < 1 or > 30_000 ||
            !int.TryParse(slot.DelayMs, NumberStyles.Integer, CultureInfo.InvariantCulture, out var milliseconds) ||
            milliseconds is < 0 or > 3_600_000)
        {
            Status = $"{slot.Title}: N и M — от 1 до 30 000, задержка — от 0 до 3 600 000 мс";
            return false;
        }

        delay = TimeSpan.FromMilliseconds(milliseconds);
        return true;
    }

    /// <summary>Читает границы оси для случайного добавления точек.</summary>
    private bool TryRange(string from, string to, string axis, out AxisRange range)
    {
        range = default;
        if (!AxisRange.TryParseValue(from, out var min) || !AxisRange.TryParseValue(to, out var max) || min >= max)
        {
            Status = $"Диапазон {axis}: введите конечные числа, от должно быть меньше до";
            return false;
        }

        range = new AxisRange(min, max);
        return true;
    }
}
