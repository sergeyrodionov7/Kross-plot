using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;
using KrossPlot.Chart;
using KrossPlot.Services;

namespace KrossPlot.ViewModels;

/// <summary>Главный экран. Модель намеренно тонкая: только вызывает сервисы и показывает их результат.</summary>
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
    public MainViewModel(IFileDialogService dialogs, IClipboardService? clipboard = null,
        IPolygonPointsService? pointsService = null, System.Reactive.Concurrency.IScheduler? uiScheduler = null,
        IRecalcService? recalcService = null, IAppLog? log = null)
    {
        _dialogs = dialogs;
        _log = log ?? new MemoryAppLog();
        _clipboard = clipboard ?? new MemoryClipboardService();
        _ui = uiScheduler
              ?? (System.Threading.SynchronizationContext.Current is { } context
                  ? new System.Reactive.Concurrency.SynchronizationContextScheduler(context)
                  : System.Reactive.Concurrency.ImmediateScheduler.Instance);
        _recalc = recalcService ?? new RecalcService();
        SubscribePanel(pointsService ?? new PolygonPointsService(), _ui);
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCsvCommand), nameof(RecalculateCommand))]
    public partial IReadOnlyList<PlotPoint> Points { get; set; } = [];

    [ObservableProperty]
    public partial string Status { get; set; } = "Откройте CSV-файл X;Y;C";

    /// <summary>Диапазон оси X; null — подобрать по данным. Меняется и из графика, когда пользователь вводит крайнюю подпись.</summary>
    [ObservableProperty]
    public partial AxisRange? XRange { get; set; }

    /// <summary>Диапазон оси Y; null — подобрать по данным.</summary>
    [ObservableProperty]
    public partial AxisRange? YRange { get; set; }

    /// <summary>Название оси X; пользователь правит его щелчком по названию на графике.</summary>
    [ObservableProperty]
    public partial string XTitle { get; set; } = CrossPlot.DefaultXTitle;

    /// <summary>Название оси Y.</summary>
    [ObservableProperty]
    public partial string YTitle { get; set; } = CrossPlot.DefaultYTitle;

    /// <summary>Что делает мышь на графике: обычный режим или зум прямоугольником.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZoomMode), nameof(IsPolygonMode))]
    public partial CrossPlotMode Mode { get; set; }

    /// <summary>Включён ли зум — для кнопки-переключателя «Зум».</summary>
    public bool IsZoomMode
    {
        get => Mode == CrossPlotMode.Zoom;
        set => Mode = value ? CrossPlotMode.Zoom : CrossPlotMode.Normal;
    }

    /// <summary>Включено ли рисование полигона — для кнопки-переключателя «Выделить полигон».</summary>
    public bool IsPolygonMode
    {
        get => Mode == CrossPlotMode.Polygon;
        set => Mode = value ? CrossPlotMode.Polygon : CrossPlotMode.Normal;
    }

    /// <summary>Готовые полигоны. График добавляет и удаляет их сам, сюда приходит новый список.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PlotPolygon> Polygons { get; set; } = [];

    /// <summary>Цвет следующего полигона.</summary>
    [ObservableProperty]
    public partial Color PolygonColor { get; set; } = Color.Parse("#FF8000");

    /// <summary>Цвета, из которых выбирают цвет полигона.</summary>
    public IReadOnlyList<Color> PolygonColors => ChartPalette.Colors;

    [RelayCommand]
    private void SetPolygonColor(Color color) => PolygonColor = color;

    /// <summary>Вернуть оси к подбору по данным: снова видны все точки.</summary>
    [RelayCommand]
    private void ResetZoom()
    {
        XRange = null;
        YRange = null;
    }

    [RelayCommand]
    private async Task OpenCsvAsync()
    {
        var stream = await _dialogs.OpenCsvAsync();
        if (stream is null)
            return;
        await using (stream)
            await LoadAsync(stream, "файл");
    }

    /// <summary>Выгружает текущие точки (в том числе пересчитанные) в CSV. Недоступна, пока точек нет.</summary>
    [RelayCommand(CanExecute = nameof(HasPoints))]
    private async Task ExportCsvAsync()
    {
        var stream = await _dialogs.SaveCsvAsync();
        if (stream is null)
            return;
        // Берём список один раз: если точки поменяются во время записи, в файл всё равно попадёт один целый набор.
        var points = Points;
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

    private bool HasPoints() => Points.Count > 0;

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
            Points = loaded;
            // Новые данные — оси снова подбираются по ним, чтобы были видны все точки (US-3, сценарий 1).
            XRange = null;
            YRange = null;
            // Полигоны рисовались по прежним данным: у нового файла другие точки и, как правило, другие диапазоны.
            Polygons = [];
            Status = $"{name}: загружено точек — {Points.Count}";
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
