using System;
using System.Collections.Generic;
using System.IO;
using RxVoid = ReactiveUI.Primitives.RxVoid;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Avalonia.Media;
using KrossPlot.Chart;
using KrossPlot.Services;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace KrossPlot.ViewModels;

/// <summary>
/// Главный экран. Модель намеренно тонкая: только вызывает сервисы и показывает их результат.
/// Свойства — [Reactive] (ReactiveUI), команды — ReactiveCommand: доступность кнопок задаётся потоком из WhenAnyValue.
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    private readonly IFileDialogService _dialogs;
    private readonly IAppLog _log;

    public MainViewModel() : this(new NullFileDialogService()) { }

    /// <param name="dialogs">Диалоги открытия и сохранения файлов.</param>
    /// <param name="clipboard">Буфер обмена для «Копировать»; не задан — копирование в память (для редактора и тестов).</param>
    /// <param name="pointsService">Rx-сервис списка точек в полигонах; не задан — обычный.</param>
    /// <param name="uiScheduler">Куда возвращать результаты Rx (UI-поток); не задан — текущий контекст синхронизации.</param>
    /// <param name="recalcService">Rx-сервис «Пересчитать» / «Пересоздать»; не задан — обычный.</param>
    /// <param name="log">Журнал; не задан — в памяти (для редактора и тестов).</param>
    /// <param name="frameScheduler">Часы кадров графика (склейка изменений точек); в тестах — виртуальные.</param>
    public MainViewModel(IFileDialogService dialogs, IClipboardService? clipboard = null,
        IPolygonPointsService? pointsService = null, System.Reactive.Concurrency.IScheduler? uiScheduler = null,
        IRecalcService? recalcService = null, IAppLog? log = null, System.Reactive.Concurrency.IScheduler? frameScheduler = null)
    {
        _dialogs = dialogs;
        _log = log ?? new MemoryAppLog();
        _clipboard = clipboard ?? new MemoryClipboardService();
        _ui = uiScheduler
              ?? (System.Threading.SynchronizationContext.Current is { } context
                  ? new System.Reactive.Concurrency.SynchronizationContextScheduler(context)
                  : System.Reactive.Concurrency.ImmediateScheduler.Instance);
        _recalc = recalcService ?? new RecalcService();
        Chart = new CrossPlotModel(pointsService, _ui, frameScheduler);
        // Отклонённые графиком изменения точек — в журнал (DoD «Наблюдаемость»).
        Chart.Rejected.Subscribe(r => _log.Error($"Изменение точек отклонено: {r.Reason}"));

        // Производные свойства: при изменении исходного сообщаем и о зависимом.
        Chart.WhenAnyValue(x => x.Mode).Subscribe(_ =>
        {
            this.RaisePropertyChanged(nameof(IsZoomMode));
            this.RaisePropertyChanged(nameof(IsPolygonMode));
        });

        var hasPoints = Chart.WhenAnyValue(x => x.Points, p => p.Count > 0);
        SetPolygonColorCommand = ReactiveCommand.Create<Color>(color => Chart.PolygonColor = color);
        ResetZoomCommand = ReactiveCommand.Create(Chart.ResetAxes);
        OpenCsvCommand = ReactiveCommand.CreateFromTask(OpenCsvAsync);
        ExportCsvCommand = ReactiveCommand.CreateFromTask(ExportCsvAsync, hasPoints);

        CreatePanelCommands();
        CreateRecalcCommands(hasPoints);
        SubscribePanel();

        // Необработанная ошибка команды не должна ронять приложение: показываем её в строке состояния и пишем в журнал.
        Observable.Merge(OpenCsvCommand.ThrownExceptions, ExportCsvCommand.ThrownExceptions, CopyPanelCommand.ThrownExceptions,
                RecalculateCommand.ThrownExceptions)
            .Subscribe(ex =>
            {
                Status = $"Ошибка: {ex.Message}";
                _log.Error(Status);
            });
    }

    /// <summary>
    /// Модель графика из библиотеки: точки, полигоны, оси, названия, режим. XAML привязывает к ней контрол CrossPlot.
    /// </summary>
    public CrossPlotModel Chart { get; }

    [Reactive]
    public partial string Status { get; set; } = "Откройте CSV-файл X;Y;C";

    /// <summary>Включён ли зум — для кнопки-переключателя «Зум».</summary>
    public bool IsZoomMode
    {
        get => Chart.Mode == CrossPlotMode.Zoom;
        set => Chart.Mode = value ? CrossPlotMode.Zoom : CrossPlotMode.Normal;
    }

    /// <summary>Включено ли рисование полигона — для кнопки-переключателя «Выделить полигон».</summary>
    public bool IsPolygonMode
    {
        get => Chart.Mode == CrossPlotMode.Polygon;
        set => Chart.Mode = value ? CrossPlotMode.Polygon : CrossPlotMode.Normal;
    }

    /// <summary>Цвета, из которых выбирают цвет полигона.</summary>
    public IReadOnlyList<Color> PolygonColors => ChartPalette.Colors;

    public ReactiveCommand<Color, RxVoid> SetPolygonColorCommand { get; }

    /// <summary>Вернуть оси к подбору по данным: снова видны все точки.</summary>
    public ReactiveCommand<RxVoid, RxVoid> ResetZoomCommand { get; }

    public ReactiveCommand<RxVoid, RxVoid> OpenCsvCommand { get; }

    /// <summary>Выгружает текущие точки (в том числе пересчитанные) в CSV. Недоступна, пока точек нет.</summary>
    public ReactiveCommand<RxVoid, RxVoid> ExportCsvCommand { get; }

    private async Task OpenCsvAsync()
    {
        var stream = await _dialogs.OpenCsvAsync();
        if (stream is null)
            return;
        await using (stream)
            await LoadAsync(stream, "файл");
    }

    private async Task ExportCsvAsync()
    {
        var stream = await _dialogs.SaveCsvAsync();
        if (stream is null)
            return;
        // Берём список один раз: если точки поменяются во время записи, в файл всё равно попадёт один целый набор.
        var points = Chart.Points;
        try
        {
            await using (stream)
                await CsvPointWriter.WriteAsync(stream, points);
            Status = $"Выгружено точек — {points.Count}";
            _log.Info(Status);
        }
        catch (IOException ex)
        {
            Status = $"Не удалось сохранить файл: {ex.Message}";
            _log.Error(Status);
        }
    }

    /// <summary>Загружает CSV по пути к файлу (нужно для файла, переданного при запуске).</summary>
    public async Task LoadFileAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        await LoadAsync(stream, Path.GetFileName(path));
    }

    private async Task LoadAsync(Stream stream, string name)
    {
        try
        {
            var loaded = await CsvPointReader.ReadAsync(stream);
            // Идущий пересчёт относится к старым точкам — останавливаем его до замены данных.
            StopJob();
            Chart.Points = loaded;
            // Новые данные — оси снова подбираются по ним, чтобы были видны все точки (US-3, сценарий 1).
            Chart.ResetAxes();
            // Полигоны рисовались по прежним данным: у нового файла другие точки и, как правило, другие диапазоны.
            Chart.Polygons = [];
            Status = $"{name}: загружено точек — {loaded.Count}";
            _log.Info(Status);
        }
        catch (CsvFormatException ex)
        {
            // Точки не трогаем: на графике остаётся то, что было до попытки загрузки.
            Status = ex.Message;
            _log.Error($"{name}: {ex.Message}");
        }
    }
}
