using System.Windows.Input;
using System.Reactive.Concurrency;
using System.Reactive.Subjects;
using Avalonia.Media;
using CrossPlot.Chart;
using CrossPlot.Services;
using CrossPlot.ViewModels;
using Microsoft.Reactive.Testing;

namespace CrossPlot.Tests;

/// <summary>
/// Правая панель: Rx-сервис точек в полигонах и модель панели (задача T11, история US-4, сценарии 1, 3, 4).
/// Время в тестах виртуальное (TestScheduler): задержки Throttle проверяются без настоящего ожидания.
/// </summary>
public class PolygonPointsTests
{
    private static readonly PlotPolygon A = new("A", [new(0, 0), new(4, 0), new(4, 4), new(0, 4)], Colors.Orange);

    // Пример из таблицы краёв: (2;2) внутри A, (4;2) на границе, (5;5) снаружи.
    private static readonly PlotPoint[] Points = [new(2, 2, 40), new(4, 2, 55), new(5, 5, 10)];

    [Fact]
    public void Точки_в_полигоне_с_номерами_как_в_файле()
    {
        var rows = PolygonPointsService.Compute(Points, [A]);

        Assert.Equal([new PointRef(1, 2, 2, 40, "A"), new PointRef(2, 4, 2, 55, "A")], rows);
    }

    [Fact]
    public void Без_полигонов_в_панели_все_точки()
    {
        var rows = PolygonPointsService.Compute(Points, []);

        Assert.Equal([1, 2, 3], rows.Select(r => r.Number));
        Assert.All(rows, r => Assert.Equal("", r.Polygon));
    }

    [Fact]
    public void Список_приходит_после_затишья_50_мс_частые_изменения_склеиваются()
    {
        var time = new TestScheduler();
        var service = new PolygonPointsService(time, time);
        var points = new BehaviorSubject<IReadOnlyList<PlotPoint>>(Points);
        var polygons = new BehaviorSubject<IReadOnlyList<PlotPolygon>>([]);
        var results = new List<IReadOnlyList<PointRef>>();
        using var _ = service.PointsInPolygons(points, polygons).Subscribe(results.Add);

        time.AdvanceBy(TimeSpan.FromMilliseconds(20).Ticks);
        polygons.OnNext([A]);                                   // через 20 мс — ещё одно изменение
        time.AdvanceBy(TimeSpan.FromMilliseconds(40).Ticks);    // от него прошло 40 мс — тишины ещё нет
        Assert.Empty(results);

        time.AdvanceBy(TimeSpan.FromMilliseconds(20).Ticks);    // 60 мс тишины — расчёт
        var single = Assert.Single(results);
        Assert.Equal(2, single.Count);                          // посчитан последний ввод, с полигоном A
    }

    [Fact]
    public void Удаление_полигона_во_время_расчёта_старый_список_до_панели_не_доходит()
    {
        var time = new TestScheduler();
        var background = new TestScheduler(); // фоновый расчёт идёт, только когда мы «двигаем» его время
        var service = new PolygonPointsService(time, background);
        var points = new BehaviorSubject<IReadOnlyList<PlotPoint>>(Points);
        var polygons = new BehaviorSubject<IReadOnlyList<PlotPolygon>>([A]);
        var results = new List<IReadOnlyList<PointRef>>();
        using var _ = service.PointsInPolygons(points, polygons).Subscribe(results.Add);

        time.AdvanceBy(TimeSpan.FromMilliseconds(60).Ticks);   // расчёт списка по A запущен, но ещё не закончен
        polygons.OnNext([]);                                   // а пользователь уже удалил A
        time.AdvanceBy(TimeSpan.FromMilliseconds(60).Ticks);   // запущен расчёт без полигонов
        background.Start();                                    // оба фоновых расчёта завершаются

        var single = Assert.Single(results);                   // Switch выкинул устаревший список по A
        Assert.Equal(3, single.Count);
        Assert.All(single, r => Assert.Equal("", r.Polygon));
    }

    /// <summary>Модель главного экрана с четырьмя точками, где всё считается мгновенно; буфер обмена можно подставить свой.</summary>
    private static MainViewModel PanelModel(MemoryClipboardService? clipboard = null)
    {
        // Всё мгновенно: и затишье, и фон, и возврат в UI-поток.
        var vm = new MainViewModel(new NullFileDialogService(), clipboard,
            new PolygonPointsService(ImmediateScheduler.Instance, ImmediateScheduler.Instance), ImmediateScheduler.Instance);
        vm.Chart.Points = [new(2, 2, 40), new(4, 2, 55), new(5, 5, 10), new(1, 3, 90)];
        return vm;
    }

    [Fact]
    public void Без_полигонов_сортировки_нет_и_панель_показывает_все_точки()
    {
        var vm = PanelModel();

        Assert.Equal(4, vm.PanelRows.Count);
        Assert.False(((ICommand)vm.SortByCommand).CanExecute(PanelColumn.C));
        Assert.StartsWith("Все точки — 4", vm.PanelTitle);
    }

    [Fact]
    public async Task Сортировка_по_C_по_возрастанию_и_повторным_щелчком_по_убыванию()
    {
        var vm = PanelModel();
        vm.Chart.Polygons = [A];

        await vm.SortByCommand.Execute(PanelColumn.C);
        Assert.Equal([1, 2, 4], vm.PanelRows.Select(r => r.Number));      // C: 40, 55, 90
        await vm.SortByCommand.Execute(PanelColumn.C);
        Assert.Equal([4, 2, 1], vm.PanelRows.Select(r => r.Number));
        Assert.Contains("C ↓", vm.SortText);
    }

    [Fact]
    public async Task Копировать_кладёт_показанные_строки_как_CSV_номер_X_Y_C()
    {
        var clipboard = new MemoryClipboardService();
        var vm = PanelModel(clipboard);
        vm.Chart.Polygons = [A];
        vm.Chart.Points = [new(2, 2, 40), new(4, 2, 55)];

        await vm.CopyPanelCommand.Execute();

        Assert.Equal("1;2;2;40\n2;4;2;55", clipboard.Text);   // пример из таблицы краёв
    }

    [Fact]
    public async Task Удаление_полигона_из_панели_возвращает_все_точки_и_сбрасывает_сортировку()
    {
        var vm = PanelModel();
        vm.Chart.Polygons = [A];
        await vm.SortByCommand.Execute(PanelColumn.C);
        await vm.SortByCommand.Execute(PanelColumn.C);

        await vm.DeletePolygonCommand.Execute(vm.Chart.Polygons[0]);

        Assert.Empty(vm.Chart.Polygons);
        Assert.Equal([1, 2, 3, 4], vm.PanelRows.Select(r => r.Number));
        Assert.Equal(PanelColumn.Number, vm.SortColumn);
    }

    [Fact]
    public async Task Панель_сворачивается_и_разворачивается()
    {
        var vm = PanelModel();

        await vm.TogglePanelCommand.Execute();
        Assert.False(vm.IsPanelOpen);
        await vm.TogglePanelCommand.Execute();
        Assert.True(vm.IsPanelOpen);
    }
}
