using System;
using System.Collections.Generic;
using System.Linq;
using RxVoid = ReactiveUI.Primitives.RxVoid;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading.Tasks;
using CrossPlot.Chart;
using CrossPlot.Services;
using CrossPlot.Services.Scripting;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace CrossPlot.ViewModels;

/// <summary>
/// Три одновременные работы над точками (ТЗ v3, US-9; задачи T28–T30): «Пересчитать», «Добавить», «Удалить».
/// Таймер, порядок и отмену ведёт Rx-сервис <see cref="IRecalcService"/>. Работы читают снимок точек
/// (<see cref="CrossPlotModel.Snapshot"/>), а их события становятся изменениями <see cref="PointChange"/> по ключу и идут
/// в асинхронный вход графика <see cref="CrossPlotModel.Connect"/> — у каждой работы своё подключение.
/// Набор точек меняет только модель графика, пачками раз в кадр, поэтому работы не мешают друг другу.
/// У каждой работы свой слот: задержка, кнопка «старт/Стоп», своя подписка. «Стоп всё» и загрузка файла останавливают все три.
/// </summary>
public partial class MainViewModel
{
    private readonly IScheduler _ui;
    private readonly IRecalcService _recalc;

    /// <summary>Текст скрипта пересчёта одной точки.</summary>
    [Reactive]
    public partial string ScriptText { get; set; } = PointScript.Template;

    /// <summary>Ошибки компиляции скрипта (пусто — ошибок нет).</summary>
    [Reactive]
    public partial string ScriptErrors { get; set; } = "";

    /// <summary>Работа «Пересчитать»: скрипт по точкам, по кругу (имя кнопки прежнее, В-27).</summary>
    public JobSlot RecalcSlot { get; } = new("Пересчитать", "500");

    /// <summary>Работа «Добавить»: случайные точки в диапазонах (В-28).</summary>
    public JobSlot AddSlot { get; } = new("Добавить", "300");

    /// <summary>Работа «Удалить»: случайные точки по одной (В-29).</summary>
    public JobSlot RemoveSlot { get; } = new("Удалить", "1000");

    /// <summary>Диапазон X для «Добавить»: от.</summary>
    [Reactive]
    public partial string AddXFrom { get; set; } = "0";

    /// <summary>Диапазон X для «Добавить»: до.</summary>
    [Reactive]
    public partial string AddXTo { get; set; } = "100";

    /// <summary>Диапазон Y для «Добавить»: от.</summary>
    [Reactive]
    public partial string AddYFrom { get; set; } = "0";

    /// <summary>Диапазон Y для «Добавить»: до.</summary>
    [Reactive]
    public partial string AddYTo { get; set; } = "100";

    /// <summary>Сколько точек добавить.</summary>
    [Reactive]
    public partial string AddCount { get; set; } = "100";

    /// <summary>Сколько точек удалить.</summary>
    [Reactive]
    public partial string RemoveCount { get; set; } = "100";

    /// <summary>Идёт ли хотя бы одна работа.</summary>
    public bool IsRunning => RecalcSlot.IsRunning || AddSlot.IsRunning || RemoveSlot.IsRunning;

    /// <summary>Кнопка «Пересчитать»: запустить пересчёт, а пока он идёт — остановить его.</summary>
    public ReactiveCommand<RxVoid, RxVoid> RecalculateCommand { get; private set; } = null!;

    /// <summary>Кнопка «Добавить»: запустить добавление, а пока оно идёт — остановить его.</summary>
    public ReactiveCommand<RxVoid, RxVoid> AddCommand { get; private set; } = null!;

    /// <summary>Кнопка «Удалить»: запустить удаление, а пока оно идёт — остановить его.</summary>
    public ReactiveCommand<RxVoid, RxVoid> RemoveCommand { get; private set; } = null!;

    /// <summary>«Стоп всё»: остановить все три работы.</summary>
    public ReactiveCommand<RxVoid, RxVoid> StopCommand { get; private set; } = null!;

    /// <summary>
    /// Доступность кнопок — потоком. Кнопка работы доступна, пока работа идёт (это её «Стоп»)
    /// или пока её можно начать: «Пересчитать» и «Удалить» — когда есть точки, «Добавить» — всегда.
    /// «Стоп всё» — когда идёт хоть одна работа.
    /// </summary>
    private void CreateRecalcCommands(IObservable<bool> hasPoints)
    {
        IObservable<bool> Running(JobSlot slot) => slot.WhenAnyValue(x => x.IsRunning);

        RecalculateCommand = ReactiveCommand.CreateFromTask(() => RecalcSlot.IsRunning ? StopSlot(RecalcSlot) : RecalculateAsync(),
            Running(RecalcSlot).CombineLatest(hasPoints, (running, any) => running || any));
        AddCommand = ReactiveCommand.Create(() => { if (AddSlot.IsRunning) StopSlotNow(AddSlot); else StartAdd(); });
        RemoveCommand = ReactiveCommand.Create(() => { if (RemoveSlot.IsRunning) StopSlotNow(RemoveSlot); else StartRemove(); },
            Running(RemoveSlot).CombineLatest(hasPoints, (running, any) => running || any));

        var anyRunning = Running(RecalcSlot).CombineLatest(Running(AddSlot), Running(RemoveSlot), (a, b, c) => a || b || c);
        anyRunning.Subscribe(_ => this.RaisePropertyChanged(nameof(IsRunning)));
        StopCommand = ReactiveCommand.Create(StopAllWithStatus, anyRunning);
    }

    /// <summary>
    /// «Пересчитать»: компилирует скрипт в фоне и запускает пересчёт точек по кругу.
    /// Ошибка компиляции — пересчёт не начинается, ошибки показываются под скриптом.
    /// </summary>
    private async Task RecalculateAsync()
    {
        var slot = RecalcSlot;
        if (!TryParseDelay(slot, out var interval))
            return;

        // Компиляция — уже часть работы: «Стоп» во время неё отменяет запуск.
        slot.Stop();
        var generation = slot.Generation;
        slot.IsRunning = true;
        Status = "Компилирую скрипт…";

        // Первая компиляция Roslyn занимает 1–3 с — не в UI-потоке.
        var code = ScriptText;
        var (script, errors) = await Task.Run(() => PointScript.Compile(code));
        if (generation != slot.Generation)
            return; // пока компилировали, нажали «Стоп» или загрузили файл
        if (script is null)
        {
            slot.IsRunning = false;
            ScriptErrors = string.Join("\n", errors);
            Status = errors.Count == 1 ? $"Ошибка в скрипте: {errors[0]}" : $"Ошибок в скрипте — {errors.Count}: {errors[0]} …";
            _log.Error("Скрипт не скомпилирован: " + string.Join("; ", errors));
            return;
        }
        ScriptErrors = "";

        var failed = 0;
        _log.Info($"Пересчёт запущен: точек {Chart.Points.Count}, задержка {interval.TotalMilliseconds} мс");
        StartJob(slot, _recalc.Recalculate(() => Chart.Snapshot, script.RunAsync, interval), update =>
        {
            switch (update.Kind)
            {
                case PointUpdateKind.Started:
                    Status = $"Пересчёт: точка №{update.Key + 1}, всего точек {Chart.Points.Count}";
                    break;
                case PointUpdateKind.Failed:
                    // Точка остаётся прежней, пересчёт идёт дальше (таблица краёв этапа 2 ТЗ v2, В19).
                    failed++;
                    _log.Error(update.Error!);
                    Status = $"{update.Error} — точка пропущена, пересчёт идёт дальше (ошибок: {failed}, подробности в журнале)";
                    break;
            }
        }, "Пересчёт");
    }

    /// <summary>«Добавить»: проверяет ввод и запускает появление случайных точек в заданных диапазонах.</summary>
    private void StartAdd()
    {
        var slot = AddSlot;
        if (!TryParseDelay(slot, out var interval) || !TryParseCount(AddCount, "добавить", out var count)
            || !TryRange(AddXFrom, AddXTo, "X", out var x) || !TryRange(AddYFrom, AddYTo, "Y", out var y))
            return;

        _log.Info($"Добавление запущено: точек {count}, X {x.Min}…{x.Max}, Y {y.Min}…{y.Max}, задержка {interval.TotalMilliseconds} мс");
        var added = 0;
        StartJob(slot, _recalc.Add(count, x, y, interval, () => Chart.Snapshot), update =>
        {
            if (update.Kind == PointUpdateKind.Added)
                Status = $"Добавление: точка {++added} из {count}";
        }, "Добавление");
    }

    /// <summary>«Удалить»: проверяет ввод и запускает удаление случайных точек по одной.</summary>
    private void StartRemove()
    {
        var slot = RemoveSlot;
        if (!TryParseDelay(slot, out var interval) || !TryParseCount(RemoveCount, "удалить", out var count))
            return;

        _log.Info($"Удаление запущено: точек {count}, задержка {interval.TotalMilliseconds} мс");
        var removed = 0;
        StartJob(slot, _recalc.Remove(count, interval, () => Chart.Snapshot), update =>
        {
            if (update.Kind == PointUpdateKind.Removed)
                Status = $"Удаление: точка №{update.Key + 1} ({++removed} из {count})";
        }, "Удаление");
    }

    /// <summary>Кнопка работы в режиме «Стоп»: останавливает только эту работу.</summary>
    private Task StopSlot(JobSlot slot)
    {
        StopSlotNow(slot);
        return Task.CompletedTask;
    }

    /// <summary>Останавливает одну работу и пишет об этом в строку состояния и журнал.</summary>
    private void StopSlotNow(JobSlot slot)
    {
        StopWork(slot);
        Status = $"{slot.Title}: остановлено (задержка {slot.DelayMs} мс). Точек — {Chart.Points.Count}";
        _log.Info(Status);
    }

    /// <summary>«Стоп всё»: останавливает все работы и пишет об этом в строку состояния и журнал.</summary>
    private void StopAllWithStatus()
    {
        StopAll();
        Status = $"Остановлено. Точек — {Chart.Points.Count}";
        _log.Info(Status);
    }

    /// <summary>Останавливает все три работы (загрузка файла, «Стоп всё»).</summary>
    private void StopAll()
    {
        StopWorkAndLog(RecalcSlot);
        StopWorkAndLog(AddSlot);
        StopWorkAndLog(RemoveSlot);
    }

    /// <summary>Останавливает запущенный слот и записывает его задержку в журнал.</summary>
    private void StopWorkAndLog(JobSlot slot)
    {
        if (!slot.IsRunning)
            return;
        StopWork(slot);
        _log.Info($"{slot.Title}: остановлено (задержка {slot.DelayMs} мс). Точек — {Chart.Points.Count}");
    }

    /// <summary>
    /// Останавливает работу слота: отписка отменяет идущий шаг и закрывает её подключение к графику.
    /// У пересчёта ещё и скрытые точки снова становятся видны — скрывает точки только он.
    /// </summary>
    private void StopWork(JobSlot slot)
    {
        slot.Stop();
        if (slot == RecalcSlot && Chart.HiddenPoints.Count > 0)
            Chart.HiddenPoints = new HashSet<int>();
    }

    /// <summary>Событие работы — изменения точек по ключу для асинхронного входа графика.</summary>
    internal static IEnumerable<PointChange> ToChanges(PointUpdate update) => update.Kind switch
    {
        // На время шага скрипта точка скрыта.
        PointUpdateKind.Started => [new PointChange.HideKey(update.Key)],
        PointUpdateKind.Finished => [new PointChange.UpdateKey(update.Key, update.Point), new PointChange.ShowKey(update.Key)],
        // Шаг упал — точка прежняя и снова видна.
        PointUpdateKind.Failed => [new PointChange.ShowKey(update.Key)],
        PointUpdateKind.Added => [new PointChange.Add(update.Point)],
        PointUpdateKind.Removed => [new PointChange.RemoveKey(update.Key)],
        _ => [],
    };

    /// <summary>
    /// Запускает работу в слоте: её изменения точек идут в график через своё подключение, события — в строку состояния.
    /// Прежняя работа этого же слота перед этим останавливается; другие слоты не трогаются.
    /// </summary>
    /// <param name="onUpdate">Что показать в строке состояния и журнале по событию работы (точки меняет график).</param>
    /// <param name="name">Название работы для сообщений: «Пересчёт», «Добавление», «Удаление».</param>
    private void StartJob(JobSlot slot, IObservable<PointUpdate> updates, Action<PointUpdate> onUpdate, string name)
    {
        StopWork(slot);
        var generation = slot.Generation;
        slot.IsRunning = true;

        // Один запуск работы на двух слушателей: график (изменения точек) и строка состояния.
        // Без Publish скрипт выполнялся бы дважды.
        var shared = updates.Publish();
        var connection = Chart.Connect(shared.SelectMany(ToChanges));
        // Работа кончилась сама — подключение не обрываем: последние изменения ещё ждут кадра,
        // график применит их и закроет подключение сам. Обрываем только при «Стоп» и ошибке.
        var finished = false;
        var chart = Disposable.Create(() =>
        {
            if (!finished)
                connection.Dispose();
        });
        var status = shared
            .ObserveOn(_ui)
            .Where(_ => generation == slot.Generation)
            .Subscribe(
                update =>
                {
                    if (update.Kind == PointUpdateKind.Stopped)
                    {
                        // Работа закончилась сама: точек не осталось или достигнут предел.
                        finished = true;
                        StopWork(slot);
                        Status = $"{name}: {update.Error} (задержка {slot.DelayMs} мс). Точек — {Chart.Points.Count}";
                        _log.Info(Status);
                        return;
                    }
                    onUpdate(update);
                },
                error =>
                {
                    if (generation != slot.Generation)
                        return;
                    StopWork(slot);
                    Status = $"{name}: остановлено из-за ошибки (задержка {slot.DelayMs} мс) — {error.Message}";
                    _log.Error(Status);
                },
                () =>
                {
                    if (generation != slot.Generation)
                        return;
                    finished = true;
                    StopWork(slot);
                    Status = $"{name}: готово (задержка {slot.DelayMs} мс), точек — {Chart.Points.Count}";
                    _log.Info(Status);
                });
        slot.Job.Disposable = new CompositeDisposable(status, chart, shared.Connect());
    }

    /// <summary>Разбирает задержку работы (целое число мс от 0 до 3 600 000). Не подошла — сообщение и false.</summary>
    private bool TryParseDelay(JobSlot slot, out TimeSpan interval)
    {
        interval = default;
        if (!int.TryParse(slot.DelayMs?.Trim(), out var ms) || ms is < 0 or > 3_600_000)
        {
            Status = $"{slot.Title}: задержка — целое число миллисекунд от 0 до 3 600 000";
            return false;
        }
        interval = TimeSpan.FromMilliseconds(ms);
        return true;
    }

    /// <summary>Разбирает число точек для «Добавить» или «Удалить» (1–30 000). Ошибка — сообщение и false.</summary>
    private bool TryParseCount(string text, string action, out int count)
    {
        if (!int.TryParse(text?.Trim(), out count) || count is < 1 or > CrossPlotModel.MaxPoints)
        {
            Status = $"Сколько {action}: число от 1 до {CrossPlotModel.MaxPoints}";
            return false;
        }
        return true;
    }

    /// <summary>Разбирает диапазон одной оси: оба значения — числа, «от» меньше «до». Ошибка — сообщение и false.</summary>
    private bool TryRange(string from, string to, string axis, out AxisRange range)
    {
        range = default;
        if (!AxisRange.TryParseValue(from, out var min) || !AxisRange.TryParseValue(to, out var max))
        {
            Status = $"Диапазон {axis}: введите числа «от» и «до»";
            return false;
        }
        if (min >= max)
        {
            Status = $"Диапазон {axis}: «от» должно быть меньше «до»";
            return false;
        }
        range = new AxisRange(min, max);
        return true;
    }
}
