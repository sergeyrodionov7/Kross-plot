using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RxVoid = ReactiveUI.Primitives.RxVoid;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Threading.Tasks;
using KrossPlot.Chart;
using KrossPlot.Services;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace KrossPlot.ViewModels;

/// <summary>Столбец правой панели, по которому сортируют.</summary>
public enum PanelColumn
{
    Number,
    X,
    Y,
    C,
    Polygon,
}

/// <summary>
/// Правая панель (T11, US-4, сценарии 1, 3, 4, 5): точки в полигонах — номер, X, Y, C, полигон.
/// Список считает Rx-сервис; модель только подписывается и сортирует готовый список.
/// Сортировка доступна, только когда есть полигоны; «Копировать» кладёт показанные строки в буфер как CSV «номер;X;Y;C».
/// </summary>
public partial class MainViewModel
{
    private readonly IClipboardService _clipboard;
    private IDisposable? _panelSubscription;
    private IReadOnlyList<PointRef> _computedRows = [];

    /// <summary>Строки панели в показанном порядке.</summary>
    [Reactive]
    public partial IReadOnlyList<PointRef> PanelRows { get; set; } = [];

    /// <summary>Развёрнута ли панель; свёрнутая отдаёт место графику.</summary>
    [Reactive]
    public partial bool IsPanelOpen { get; set; } = true;

    /// <summary>По какому столбцу отсортирован список.</summary>
    [Reactive]
    public partial PanelColumn SortColumn { get; set; } = PanelColumn.Number;

    /// <summary>Сортировка по убыванию.</summary>
    [Reactive]
    public partial bool SortDescending { get; set; }

    /// <summary>Есть ли полигоны: без них сортировки нет, а в панели все точки.</summary>
    public bool HasPolygons => Polygons.Count > 0;

    /// <summary>Заголовок панели: что в ней сейчас и сколько.</summary>
    public string PanelTitle => HasPolygons
        ? $"Точки в полигонах — {PanelRows.Count}"
        : $"Все точки — {PanelRows.Count} (полигонов нет)";

    /// <summary>Подсказка над списком: как он отсортирован и можно ли сортировать.</summary>
    public string SortText => !HasPolygons
        ? "Сортировка появится, когда будет хотя бы один полигон"
        : $"Сортировка: {SortColumn switch { PanelColumn.Number => "№", PanelColumn.Polygon => "полигон", var c => c.ToString() }} {(SortDescending ? "↓" : "↑")} — щёлкните заголовок столбца";

    /// <summary>
    /// Щелчок по заголовку столбца: первый раз — по возрастанию, повторный — по убыванию.
    /// Доступна, только когда есть полигоны.
    /// </summary>
    public ReactiveCommand<PanelColumn, RxVoid> SortByCommand { get; private set; } = null!;

    /// <summary>Кладёт показанные строки в буфер обмена: «номер;X;Y;C», десятичная точка.</summary>
    public ReactiveCommand<RxVoid, RxVoid> CopyPanelCommand { get; private set; } = null!;

    /// <summary>Удаляет полигон из панели (то же, что правый щелчок по нему на графике).</summary>
    public ReactiveCommand<PlotPolygon, RxVoid> DeletePolygonCommand { get; private set; } = null!;

    public ReactiveCommand<RxVoid, RxVoid> TogglePanelCommand { get; private set; } = null!;

    private void CreatePanelCommands()
    {
        this.WhenAnyValue(x => x.Polygons).Subscribe(polygons =>
        {
            this.RaisePropertyChanged(nameof(HasPolygons));
            this.RaisePropertyChanged(nameof(PanelTitle));
            this.RaisePropertyChanged(nameof(SortText));
            if (polygons.Count == 0)
            {
                // Без полигонов сортировки нет — возвращаем порядок номеров.
                SortColumn = PanelColumn.Number;
                SortDescending = false;
            }
        });
        this.WhenAnyValue(x => x.PanelRows).Subscribe(_ => this.RaisePropertyChanged(nameof(PanelTitle)));
        this.WhenAnyValue(x => x.SortColumn, x => x.SortDescending).Subscribe(_ => this.RaisePropertyChanged(nameof(SortText)));

        SortByCommand = ReactiveCommand.Create<PanelColumn>(SortBy, this.WhenAnyValue(x => x.Polygons, p => p.Count > 0));
        CopyPanelCommand = ReactiveCommand.CreateFromTask(CopyPanelAsync);
        DeletePolygonCommand = ReactiveCommand.Create<PlotPolygon>(polygon =>
            Polygons = Polygons.Where(p => !ReferenceEquals(p, polygon)).ToArray());
        TogglePanelCommand = ReactiveCommand.Create(() => { IsPanelOpen = !IsPanelOpen; });
    }

    private void SubscribePanel(IPolygonPointsService service, IScheduler ui)
    {
        var points = this.WhenAnyValue(x => x.Points);
        var polygons = this.WhenAnyValue(x => x.Polygons);
        _panelSubscription = service.PointsInPolygons(points, polygons)
            .ObserveOn(ui)
            .Subscribe(rows =>
            {
                _computedRows = rows;
                ApplySort();
            });
    }

    private void SortBy(PanelColumn column)
    {
        SortDescending = SortColumn == column && !SortDescending;
        SortColumn = column;
        ApplySort();
    }

    private void ApplySort()
    {
        IEnumerable<PointRef> rows = _computedRows;
        Func<PointRef, object> key = SortColumn switch
        {
            PanelColumn.X => r => r.X,
            PanelColumn.Y => r => r.Y,
            PanelColumn.C => r => r.C,
            PanelColumn.Polygon => r => r.Polygon,
            _ => r => r.Number,
        };
        // При равных значениях — по номеру, чтобы порядок не «прыгал» при каждом обновлении.
        rows = SortDescending ? rows.OrderByDescending(key).ThenBy(r => r.Number) : rows.OrderBy(key).ThenBy(r => r.Number);
        PanelRows = rows.ToArray();
    }

    private async Task CopyPanelAsync()
    {
        await _clipboard.SetTextAsync(PanelCsv(PanelRows));
        Status = $"Скопировано строк — {PanelRows.Count}";
    }

    public static string PanelCsv(IEnumerable<PointRef> rows) =>
        string.Join('\n', rows.Select(r => string.Join(';',
            r.Number.ToString(CultureInfo.InvariantCulture),
            r.X.ToString("R", CultureInfo.InvariantCulture),
            r.Y.ToString("R", CultureInfo.InvariantCulture),
            r.C.ToString("R", CultureInfo.InvariantCulture))));
}
