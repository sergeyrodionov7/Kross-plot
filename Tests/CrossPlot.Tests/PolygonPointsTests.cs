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

    /// <summary>Проверяемый сценарий: Точки в полигоне с номерами как в файле.</summary>
    [Fact]
    public void Точки_в_полигоне_с_номерами_как_в_файле()
    {
        var rows = PolygonPointsService.Compute(Points, [A]);

        Assert.Equal([new PointRef(1, 2, 2, 40, "A"), new PointRef(2, 4, 2, 55, "A")], rows);
    }

    /// <summary>Проверяемый сценарий: Без полигонов в панели все точки.</summary>
    [Fact]
    public void Без_полигонов_в_панели_все_точки()
    {
        var rows = PolygonPointsService.Compute(Points, []);

        Assert.Equal([1, 2, 3], rows.Select(r => r.Number));
        Assert.All(rows, r => Assert.Equal("", r.Polygon));
    }

    /// <summary>Проверяемый сценарий: Список приходит после затишья 50 мс частые изменения склеиваются.</summary>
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

    /// <summary>Проверяемый сценарий: Удаление полигона во время расчёта старый список до панели не доходит.</summary>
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
        vm.LoadPointsAsync([new(2, 2, 40), new(4, 2, 55), new(5, 5, 10), new(1, 3, 90)]).GetAwaiter().GetResult();
        return vm;
    }

    /// <summary>Проверяемый сценарий: Без полигонов сортировки нет и панель показывает все точки.</summary>
    [Fact]
    public void Без_полигонов_сортировки_нет_и_панель_показывает_все_точки()
    {
        var vm = PanelModel();

        Assert.Equal(4, vm.PanelRows.Count);
        Assert.False(((ICommand)vm.SortByCommand).CanExecute(PanelColumn.C));
        Assert.StartsWith("Все точки — 4", vm.PanelTitle);
    }

    /// <summary>Проверяемый сценарий: Сортировка по C по возрастанию и повторным щелчком по убыванию.</summary>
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

    /// <summary>Проверяемый сценарий: Копировать кладёт показанные строки как CSV номер X Y C.</summary>
    [Fact]
    public async Task Копировать_кладёт_показанные_строки_как_CSV_номер_X_Y_C()
    {
        var clipboard = new MemoryClipboardService();
        var vm = PanelModel(clipboard);
        vm.Chart.Polygons = [A];
        await vm.LoadPointsAsync([new(2, 2, 40), new(4, 2, 55)]);
        vm.Chart.Polygons = [A];

        await vm.CopyPanelCommand.Execute();

        Assert.Equal("1;2;2;40\n2;4;2;55", clipboard.Text);   // пример из таблицы краёв
    }

    /// <summary>Проверяемый сценарий: Удаление полигона из панели возвращает все точки и сбрасывает сортировку.</summary>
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

    /// <summary>Проверяемый сценарий: Панель сворачивается и разворачивается.</summary>
    [Fact]
    public async Task Панель_сворачивается_и_разворачивается()
    {
        var vm = PanelModel();

        await vm.TogglePanelCommand.Execute();
        Assert.False(vm.IsPanelOpen);
        await vm.TogglePanelCommand.Execute();
        Assert.True(vm.IsPanelOpen);
    }

    /// <summary>Проверяемый сценарий: Перекрытие вложение и общая граница дают одну строку на точку.</summary>
    [Fact]
    public void Перекрытие_вложение_и_общая_граница_дают_одну_строку_на_точку()
    {
        var b = new PlotPolygon("B", [new(2, 0), new(6, 0), new(6, 4), new(2, 4)], Colors.Blue);
        var c = new PlotPolygon("C", [new(1, 1), new(2, 1), new(2, 2), new(1, 2)], Colors.Green);
        var rows = PolygonPointsService.Compute([new(2, 1, 10), new(3, 3, 20), new(1, 1, 30), new(8, 8, 40)], [A, b, c]);
        Assert.Equal([1, 2, 3], rows.Select(row => row.Number));
        Assert.Equal(["A, B, C", "A, B", "A, C"], rows.Select(row => row.Polygon));
    }

    private sealed class ControlledService : IPolygonPointsService
    {
        public List<Subject<IReadOnlyList<PointRef>>> Requests { get; } = [];
        /// <summary>Создаёт управляемый поток ответа для каждого запроса, чтобы тест сам задавал порядок прихода результатов.</summary>
        public IObservable<IReadOnlyList<PointRef>> PointsInPolygons(IObservable<PointsSnapshot> points,
            IObservable<IReadOnlyList<PlotPolygon>> polygons)
        {
            var request = new Subject<IReadOnlyList<PointRef>>();
            Requests.Add(request);
            return request;
        }
    }

    /// <summary>Проверяемый сценарий: Отложенный ответ старого кадра не заменяет строки нового.</summary>
    [Fact]
    public void Отложенный_ответ_старого_кадра_не_заменяет_строки_нового()
    {
        var ui = new TestScheduler();
        var service = new ControlledService();
        using var model = new CrossPlotModel(service, ui);
        model.SetPoints([new(1, 1, 1)]);
        ui.AdvanceBy(1);
        var oldRequest = service.Requests[^1];
        oldRequest.OnNext([new(1, 1, 1, 1, "")]);
        ui.AdvanceBy(1);
        model.SetPoints([new(2, 2, 2)]);
        oldRequest.OnNext([new(1, 99, 99, 99, "")]);
        ui.AdvanceBy(1);
        Assert.DoesNotContain(model.PointsInPolygons, row => row.X == 99);
        service.Requests[^1].OnNext([new(1, 2, 2, 2, "")]);
        ui.AdvanceBy(1);
        Assert.Equal(2, Assert.Single(model.PointsInPolygons).X);
    }
}
