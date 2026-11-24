using System;
using System.Globalization;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using CrossPlot.Chart;
using CrossPlot.Services;
using CrossPlot.Services.Scripting;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using RxVoid = ReactiveUI.Primitives.RxVoid;

namespace CrossPlot.ViewModels;

public partial class MainViewModel
{
    private readonly IScheduler _ui;
    private readonly RecalcService _recalc;
    private long _nextRunId;

    [Reactive]
    public partial string ScriptText { get; set; } = PointScript.Template;
    [Reactive]
    public partial string ScriptErrors { get; set; } = "";

    public JobSlot RecalcSlot { get; } = new("Пересчитать", "500");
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

    public bool IsRunning => RecalcSlot.IsRunning || AddSlot.IsRunning || RemoveSlot.IsRunning;
    public ReactiveCommand<RxVoid, RxVoid> RecalculateCommand { get; private set; } = null!;
    public ReactiveCommand<RxVoid, RxVoid> AddCommand { get; private set; } = null!;
    public ReactiveCommand<RxVoid, RxVoid> RemoveCommand { get; private set; } = null!;
    public ReactiveCommand<RxVoid, RxVoid> StopCommand { get; private set; } = null!;

    /// <summary>Создаёт команды трёх работ и общий стоп; доступность общего стопа следует за состояниями слотов.</summary>
    private void CreateRecalcCommands()
    {
        RecalculateCommand = ReactiveCommand.CreateFromTask(() => ToggleJobAsync(RecalcSlot));
        AddCommand = ReactiveCommand.CreateFromTask(() => ToggleJobAsync(AddSlot));
        RemoveCommand = ReactiveCommand.CreateFromTask(() => ToggleJobAsync(RemoveSlot));
        var running = RecalcSlot.WhenAnyValue(x => x.IsRunning)
            .CombineLatest(AddSlot.WhenAnyValue(x => x.IsRunning), RemoveSlot.WhenAnyValue(x => x.IsRunning),
                (recalc, add, remove) => recalc || add || remove);
        running.Subscribe(_ => this.RaisePropertyChanged(nameof(IsRunning)));
        StopCommand = ReactiveCommand.CreateFromTask(StopAllAsync, running);
    }

    /// <summary>Останавливает активный слот либо проверяет параметры и запускает его в фоне. Запуск хранит свой набор, скрипт и номер для отсечения поздних ответов.</summary>
    private async Task ToggleJobAsync(JobSlot slot)
    {
        if (slot.IsRunning)
        {
            await StopSlotAsync(slot);
            return;
        }
        if (_disposed || _stoppingCount > 0 || _pendingLoads > 0)
            return;
        if (!TrySettings(slot, out var settings))
            return;
        var x = default(AxisRange);
        var y = default(AxisRange);
        if (slot == AddSlot && (!TryRange(AddXFrom, AddXTo, "X", out x) || !TryRange(AddYFrom, AddYTo, "Y", out y)))
            return;
        slot.Cancellation?.Dispose();
        slot.Cancellation = new CancellationTokenSource();
        var token = slot.Cancellation.Token;
        var id = ++_nextRunId;
        slot.RunId = id;
        slot.IsRunning = true;
        var data = Data;
        var code = ScriptText;
        Status = $"{slot.Title}: запуск, N={settings.Count}, M={settings.Size}, задержка {settings.Delay.TotalMilliseconds} мс";
        _log.Info(Status);
        slot.Completion = Task.Run(async () =>
        {
            try
            {
                // Передаёт итог применённого пакета в UI и журнал, отбрасывая сообщения уже сменившегося запуска.
                void Progress(BatchProgress progress) => _ui.Schedule(() =>
                {
                    if (_disposed || slot.RunId != id)
                        return;
                    Status = $"{slot.Title}: пакет {progress.Number}/{settings.Count}, применено {progress.Applied}, пропущено {progress.Skipped}";
                    _log.Info(Status);
                });
                JobResult result;
                if (slot == AddSlot)
                    result = await _recalc.AddAsync(data, settings, x, y, Progress, token).ConfigureAwait(false);
                else if (slot == RemoveSlot)
                    result = await _recalc.RemoveAsync(data, settings, Progress, token).ConfigureAwait(false);
                else
                {
                    var (script, errors) = await Task.Run(() => PointScript.Compile(code), token).WaitAsync(token).ConfigureAwait(false);
                    if (script is null)
                    {
                        _ui.Schedule(() =>
                        {
                            if (!_disposed && slot.RunId == id)
                                ScriptErrors = string.Join(Environment.NewLine, errors);
                        });
                        throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
                    }
                    _ui.Schedule(() => { if (!_disposed && slot.RunId == id) ScriptErrors = ""; });
                    result = await _recalc.RecalculateAsync(data, id, settings, script.RunAsync, Progress, token).ConfigureAwait(false);
                }
                Complete(slot, id, $"{slot.Title}: {result.Reason}, пакетов {result.Batches}", false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Complete(slot, id, $"{slot.Title}: остановлено", false);
            }
            catch (Exception error)
            {
                Complete(slot, id, $"{slot.Title}: {error.Message}", true);
            }
        });
    }

    /// <summary>Публикует завершение в UI, если слот всё ещё принадлежит этому запуску; ошибку пишет в журнал.</summary>
    private void Complete(JobSlot slot, long id, string message, bool failed) => _ui.Schedule(() =>
    {
        if (_disposed || slot.RunId != id)
            return;
        slot.IsRunning = false;
        Status = message;
        if (failed) _log.Error(message);
        else _log.Info(message);
    });

    /// <summary>Отменяет одну работу и ждёт её фиксации или очистки скрытия, затем запрещает поздние UI-ответы прежнего запуска.</summary>
    private async Task StopSlotAsync(JobSlot slot)
    {
        slot.Cancellation?.Cancel();
        await slot.Completion;
        slot.RunId = ++_nextRunId;
        slot.IsRunning = false;
        Status = $"{slot.Title}: остановлено";
        _log.Info(Status);
    }

    /// <summary>Запрещает новые старты, отменяет три работы и ждёт их завершения до замены или освобождения набора.</summary>
    private async Task StopAllAsync()
    {
        _stoppingCount++;
        try
        {
            RecalcSlot.Cancellation?.Cancel();
            AddSlot.Cancellation?.Cancel();
            RemoveSlot.Cancellation?.Cancel();
            await Task.WhenAll(RecalcSlot.Completion, AddSlot.Completion, RemoveSlot.Completion);
            foreach (var slot in new[] { RecalcSlot, AddSlot, RemoveSlot })
            {
                slot.RunId = ++_nextRunId;
                slot.IsRunning = false;
            }
            Status = "Все работы остановлены";
            _log.Info(Status);
        }
        finally { _stoppingCount--; }
    }

    /// <summary>Разбирает N, M и задержку из полей слота. При неверном значении показывает причину и не запускает работу.</summary>
    private bool TrySettings(JobSlot slot, out BatchSettings settings)
    {
        settings = null!;
        if (!int.TryParse(slot.BatchCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n is < 1 or > 30_000 ||
            !int.TryParse(slot.BatchSize, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) || m is < 1 or > 30_000 ||
            !int.TryParse(slot.DelayMs, NumberStyles.Integer, CultureInfo.InvariantCulture, out var delay) || delay is < 0 or > 3_600_000)
        {
            Status = $"{slot.Title}: N и M — от 1 до 30 000, задержка — от 0 до 3 600 000 мс";
            return false;
        }
        settings = new BatchSettings(n, m, TimeSpan.FromMilliseconds(delay));
        return true;
    }

    /// <summary>Разбирает конечные границы добавления и проверяет их порядок; при ошибке называет ось в строке состояния.</summary>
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
