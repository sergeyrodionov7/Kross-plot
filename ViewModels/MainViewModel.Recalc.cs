using System;
using System.Collections.Generic;
using System.Linq;
using RxVoid = ReactiveUI.Primitives.RxVoid;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading.Tasks;
using KrossPlot.Chart;
using KrossPlot.Services;
using KrossPlot.Services.Scripting;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace KrossPlot.ViewModels;

/// <summary>
/// «Пересчитать», «Пересоздать» и «Стоп» (T13, T14, US-5).
/// Таймер, порядок точек и отмену ведёт Rx-сервис <see cref="IRecalcService"/>. Его события становятся изменениями
/// <see cref="PointChange"/> и идут в асинхронный вход графика <see cref="CrossPlotModel.Connect"/> (T20, US-7):
/// точки меняет только библиотека, пачками раз в кадр. Сама модель слушает те же события лишь ради строки состояния и журнала.
/// Одновременно идёт не больше одной работы: новая (или загрузка файла) останавливает прежнюю —
/// подключение прежней закрывается, и её запоздалые изменения до точек уже не доходят.
/// </summary>
public partial class MainViewModel
{
    private readonly IScheduler _ui;
    private readonly IRecalcService _recalc;
    private readonly SerialDisposable _job = new();

    /// <summary>Номер работы: события старой работы, пришедшие после её остановки, отбрасываются.</summary>
    private int _jobGeneration;

    /// <summary>Текст скрипта пересчёта одной точки.</summary>
    [Reactive]
    public partial string ScriptText { get; set; } = PointScript.Template;

    /// <summary>Ошибки компиляции скрипта (пусто — ошибок нет).</summary>
    [Reactive]
    public partial string ScriptErrors { get; set; } = "";

    /// <summary>Интервал между точками, мс — общий для «Пересчитать» и «Пересоздать».</summary>
    [Reactive]
    public partial string IntervalMs { get; set; } = "500";

    /// <summary>Диапазоны и число точек для «Пересоздать» — их вводит пользователь (В8, В18).</summary>
    [Reactive]
    public partial string RecreateXFrom { get; set; } = "0";

    [Reactive]
    public partial string RecreateXTo { get; set; } = "100";

    [Reactive]
    public partial string RecreateYFrom { get; set; } = "0";

    [Reactive]
    public partial string RecreateYTo { get; set; } = "100";

    [Reactive]
    public partial string RecreateCount { get; set; } = "1000";

    /// <summary>Идёт ли сейчас пересчёт или пересоздание.</summary>
    [Reactive]
    public partial bool IsRunning { get; set; }

    /// <summary>Пересчитать все точки скриптом, по одной, с интервалом; по кругу, пока не нажмут «Стоп».</summary>
    public ReactiveCommand<RxVoid, RxVoid> RecalculateCommand { get; private set; } = null!;

    /// <summary>Заменить точки случайными в заданных диапазонах; появляются по одной с тем же интервалом.</summary>
    public ReactiveCommand<RxVoid, RxVoid> RecreateCommand { get; private set; } = null!;

    /// <summary>Остановить пересчёт или пересоздание.</summary>
    public ReactiveCommand<RxVoid, RxVoid> StopCommand { get; private set; } = null!;

    /// <summary>
    /// Доступность кнопок — потоком: «Пересчитать» — когда ничего не идёт и есть точки,
    /// «Пересоздать» — когда ничего не идёт, «Стоп» — когда идёт.
    /// </summary>
    private void CreateRecalcCommands(IObservable<bool> hasPoints)
    {
        var running = this.WhenAnyValue(x => x.IsRunning);
        RecalculateCommand = ReactiveCommand.CreateFromTask(RecalculateAsync,
            running.CombineLatest(hasPoints, (isRunning, any) => !isRunning && any));
        RecreateCommand = ReactiveCommand.Create(Recreate, running.Select(isRunning => !isRunning));
        StopCommand = ReactiveCommand.Create(Stop, running);
    }

    private async Task RecalculateAsync()
    {
        if (!TryParseInterval(out var interval))
            return;

        // Компиляция — уже часть работы: «Стоп» во время неё отменяет запуск, «Пересчитать» второй раз нажать нельзя.
        StopJob();
        var generation = _jobGeneration;
        IsRunning = true;
        Status = "Компилирую скрипт…";

        // Первая компиляция Roslyn занимает 1–3 с — не в UI-потоке.
        var code = ScriptText;
        var (script, errors) = await Task.Run(() => PointScript.Compile(code));
        if (generation != _jobGeneration)
            return; // пока компилировали, нажали «Стоп» или начали другую работу
        if (script is null)
        {
            IsRunning = false;
            ScriptErrors = string.Join("\n", errors);
            Status = errors.Count == 1 ? $"Ошибка в скрипте: {errors[0]}" : $"Ошибок в скрипте — {errors.Count}: {errors[0]} …";
            _log.Error("Скрипт не скомпилирован: " + string.Join("; ", errors));
            return;
        }
        ScriptErrors = "";

        var total = Chart.Points.Count;
        var failed = 0;
        _log.Info($"Пересчёт запущен: точек {total}, интервал {interval.TotalMilliseconds} мс");
        StartJob(_recalc.Recalculate(Chart.Points, script.RunAsync, interval), update =>
        {
            switch (update.Kind)
            {
                case PointUpdateKind.Started:
                    Status = $"Пересчёт: точка {update.Index + 1} из {total}";
                    break;
                case PointUpdateKind.Failed:
                    // Точка остаётся прежней, пересчёт идёт дальше (таблица краёв этапа 2, подтверждено в В19).
                    failed++;
                    _log.Error(update.Error!);
                    Status = $"{update.Error} — точка пропущена, пересчёт идёт дальше (ошибок: {failed}, подробности в журнале)";
                    break;
            }
        }, "Пересчёт остановлен", "Пересчёт закончен");
    }

    private void Recreate()
    {
        if (!TryParseInterval(out var interval) || !TryParseRecreate(out var count, out var x, out var y))
            return;

        StopJob();
        Chart.Points = [];
        Chart.Polygons = [];
        // Оси сразу ставим на введённые диапазоны: иначе они «прыгали» бы с каждой новой точкой.
        Chart.XRange = x;
        Chart.YRange = y;
        StartJob(_recalc.Recreate(count, x, y, interval),
            update => Status = $"Пересоздание: точка {update.Index + 1} из {count}",
            "Пересоздание остановлено", "Пересоздание: готово");
        _log.Info($"Пересоздание запущено: точек {count}, X {x.Min}…{x.Max}, Y {y.Min}…{y.Max}, интервал {interval.TotalMilliseconds} мс");
    }

    private void Stop()
    {
        StopJob();
        Status = $"Остановлено. Точек — {Chart.Points.Count}";
        _log.Info(Status);
    }

    /// <summary>Останавливает текущую работу: отписка отменяет идущий шаг скрипта, скрытые точки снова видны.</summary>
    private void StopJob()
    {
        _jobGeneration++;
        _job.Disposable = null;
        IsRunning = false;
        if (Chart.HiddenPoints.Count > 0)
            Chart.HiddenPoints = new HashSet<int>();
    }

    /// <summary>Событие работы — изменения точек для асинхронного входа графика.</summary>
    internal static IEnumerable<PointChange> ToChanges(PointUpdate update) => update.Kind switch
    {
        // На время шага скрипта точка скрыта.
        PointUpdateKind.Started => [new PointChange.Hide(update.Index)],
        PointUpdateKind.Finished => [new PointChange.Update(update.Index, update.Point), new PointChange.Show(update.Index)],
        // Шаг упал — точка прежняя и снова видна.
        PointUpdateKind.Failed => [new PointChange.Show(update.Index)],
        PointUpdateKind.Added => [new PointChange.Add(update.Point)],
        _ => [],
    };

    /// <param name="onUpdate">Что показать в строке состояния и журнале по событию работы (точки меняет график).</param>
    /// <param name="stoppedText">Начало сообщения, если работа оборвалась с ошибкой.</param>
    /// <param name="doneText">Начало сообщения, если работа закончилась сама.</param>
    private void StartJob(IObservable<PointUpdate> updates, Action<PointUpdate> onUpdate, string stoppedText, string doneText)
    {
        StopJob();
        var generation = _jobGeneration;
        IsRunning = true;

        // Один запуск работы на двух слушателей: график (изменения точек) и строка состояния.
        // Без Publish скрипт выполнялся бы дважды.
        var shared = updates.Publish();
        // График подписывается первым: на завершении работы он успевает применить последнюю пачку
        // раньше, чем строка состояния сообщит «готово» с числом точек.
        var connection = Chart.Connect(shared.SelectMany(ToChanges));
        var status = shared
            .ObserveOn(_ui)
            .Where(_ => generation == _jobGeneration)
            .Subscribe(
                onUpdate,
                error =>
                {
                    if (generation != _jobGeneration)
                        return;
                    StopJob();
                    Status = $"{stoppedText}: {error.Message}";
                    _log.Error(Status);
                },
                () =>
                {
                    if (generation != _jobGeneration)
                        return;
                    StopJob();
                    Status = $"{doneText}, точек — {Chart.Points.Count}";
                    _log.Info(Status);
                });
        _job.Disposable = new CompositeDisposable(status, connection, shared.Connect());
    }

    private bool TryParseInterval(out TimeSpan interval)
    {
        interval = default;
        if (!int.TryParse(IntervalMs?.Trim(), out var ms) || ms is < 0 or > 3_600_000)
        {
            Status = "Интервал — целое число миллисекунд от 0 до 3 600 000";
            return false;
        }
        interval = TimeSpan.FromMilliseconds(ms);
        return true;
    }

    private bool TryParseRecreate(out int count, out AxisRange x, out AxisRange y)
    {
        count = 0;
        x = y = default;
        if (!int.TryParse(RecreateCount?.Trim(), out count) || count is < 1 or > CsvPointReader.MaxPoints)
        {
            Status = $"Число точек — от 1 до {CsvPointReader.MaxPoints}";
            return false;
        }
        if (!TryRange(RecreateXFrom, RecreateXTo, "X", out x) || !TryRange(RecreateYFrom, RecreateYTo, "Y", out y))
            return false;
        return true;
    }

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
