using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.IO;
using RxVoid = ReactiveUI.Primitives.RxVoid;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Avalonia.Media;
using CrossPlot.Chart;
using CrossPlot.Services;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace CrossPlot.ViewModels;

/// <summary>
/// Главный экран: владеет набором, согласует загрузку CSV и жизненный цикл работ, вызывает сервисы и показывает результаты.
/// Свойства — [Reactive] (ReactiveUI), команды — ReactiveCommand: доступность кнопок задаётся потоком из WhenAnyValue.
/// </summary>
public partial class MainViewModel : ViewModelBase, IAsyncDisposable
{
    private readonly IFileDialogService _dialogs;
    private readonly IAppLog _log;
    private bool _disposed;
    private bool _loadingCsv;

    /// <summary>Конструктор для визуального редактора XAML: без диалогов, всё остальное по умолчанию.</summary>
    public MainViewModel() : this(new NullFileDialogService()) { }

    /// <summary>
    /// Создаёт модель главного экрана: модель графика, команды и подписки.
    /// Все зависимости, кроме диалогов, можно не задавать — тогда берутся обычные; в тестах подставляют свои.
    /// </summary>
    /// <param name="dialogs">Диалоги открытия и сохранения файлов.</param>
    /// <param name="clipboard">Буфер обмена для «Копировать»; не задан — копирование в память (для редактора и тестов).</param>
    /// <param name="pointsService">Rx-сервис списка точек в полигонах; не задан — обычный.</param>
    /// <param name="uiScheduler">Куда возвращать результаты Rx (UI-поток); не задан — текущий контекст синхронизации.</param>
    /// <param name="log">Журнал; не задан — в памяти (для редактора и тестов).</param>
    public MainViewModel(IFileDialogService dialogs, IClipboardService? clipboard = null,
        IPolygonPointsService? pointsService = null, System.Reactive.Concurrency.IScheduler? uiScheduler = null,
        IAppLog? log = null)
    {
        _dialogs = dialogs;
        _log = log ?? new MemoryAppLog();
        _clipboard = clipboard ?? new MemoryClipboardService();
        Chart = new CrossPlotModel(pointsService, uiScheduler);

        // Производные свойства: при изменении исходного сообщаем и о зависимом.
        Chart.WhenAnyValue(x => x.Mode).Subscribe(_ =>
        {
            this.RaisePropertyChanged(nameof(IsZoomMode));
            this.RaisePropertyChanged(nameof(IsPolygonMode));
        });

        var hasPoints = Chart.WhenAnyValue(x => x.Points.Count, count => count > 0);
        SetPolygonColorCommand = ReactiveCommand.Create<Color>(color =>
        {
            if (System.Linq.Enumerable.Any(Chart.Polygons, polygon => polygon.Color == color))
                Status = "Этот цвет уже занят другим полигоном";
            else
                Chart.PolygonColor = color;
        });
        ResetZoomCommand = ReactiveCommand.Create(Chart.ResetAxes);
        OpenCsvCommand = ReactiveCommand.CreateFromTask(OpenCsvAsync);
        ExportCsvCommand = ReactiveCommand.CreateFromTask(ExportCsvAsync, hasPoints);

        CreatePanelCommands();
        CreateJobCommands();
        SubscribePanel();

        // Необработанная ошибка команды не должна ронять приложение: показываем её в строке состояния и пишем в журнал.
        Observable.Merge(OpenCsvCommand.ThrownExceptions, ExportCsvCommand.ThrownExceptions, CopyPanelCommand.ThrownExceptions,
                AddCommand.ThrownExceptions, RemoveCommand.ThrownExceptions)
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

    /// <summary>Проверяет вход, останавливает работы и заменяет точки вместе с настройками текущего набора.</summary>
    public async Task LoadPointsAsync(IReadOnlyList<PlotPoint> points)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (points.Count > CrossPlotModel.MaxPoints)
            throw new ArgumentException("Больше 30 000 точек.", nameof(points));

        var loaded = new ObservableCollection<PlotPoint>(points.Select(point => point.Normalize()));
        var wasLoading = _loadingCsv;
        _loadingCsv = true;
        try
        {
            await StopJobsAsync();
            ObjectDisposedException.ThrowIf(_disposed, this);
            Chart.Points = loaded;
            Chart.ResetAxes();
            Chart.Polygons = [];
        }
        finally
        {
            _loadingCsv = wasLoading;
        }
    }

    /// <summary>Дожидается остановки обеих работ и снимает подписки модели графика.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        await StopJobsAsync();
        Chart.Dispose();
    }

    /// <summary>Строка состояния внизу окна: что сделано или что пошло не так.</summary>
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

    /// <summary>Выбрать цвет следующего полигона.</summary>
    public ReactiveCommand<Color, RxVoid> SetPolygonColorCommand { get; }

    /// <summary>Вернуть оси к подбору по данным: снова видны все точки.</summary>
    public ReactiveCommand<RxVoid, RxVoid> ResetZoomCommand { get; }

    /// <summary>Открыть CSV-файл с точками через диалог.</summary>
    public ReactiveCommand<RxVoid, RxVoid> OpenCsvCommand { get; }

    /// <summary>Выгружает текущие точки в CSV. Недоступна, пока точек нет.</summary>
    public ReactiveCommand<RxVoid, RxVoid> ExportCsvCommand { get; }

    /// <summary>При активных работах сначала спрашивает разрешение остановить их, затем открывает выбор CSV.</summary>
    private async Task OpenCsvAsync()
    {
        if (_loadingCsv || _disposed)
            return;

        // Пока открыты диалоги или читается файл, нельзя запустить новую работу.
        _loadingCsv = true;
        try
        {
            if (AddSlot.IsRunning || RemoveSlot.IsRunning)
            {
                if (!await _dialogs.ConfirmStopJobsAsync() || _disposed)
                    return;
                await StopJobsAsync();
            }

            if (_disposed)
                return;
            await using var stream = await _dialogs.OpenCsvAsync();
            if (stream is not null && !_disposed)
                await LoadAsync(stream, "файл");
        }
        finally
        {
            _loadingCsv = false;
        }
    }

    /// <summary>Просит выбрать, куда сохранить, и выгружает текущие точки. Ошибка записи — сообщение в строке состояния и журнале.</summary>
    private async Task ExportCsvAsync()
    {
        var stream = await _dialogs.SaveCsvAsync();
        if (stream is null)
            return;
        // Берём список один раз: если точки поменяются во время записи, в файл всё равно попадёт один целый набор.
        IReadOnlyList<PlotPoint> points = Chart.Points.ToArray();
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

    /// <summary>
    /// Читает и проверяет весь CSV до замены набора; успешная загрузка останавливает все работы и сбрасывает оси и полигоны.
    /// Файл с ошибкой не загружается: на графике остаются прежние точки, причина — в строке состояния.
    /// </summary>
    private async Task LoadAsync(Stream stream, string name)
    {
        try
        {
            var loaded = await CsvPointReader.ReadAsync(stream);
            await LoadPointsAsync(loaded);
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
