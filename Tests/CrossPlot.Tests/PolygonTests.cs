using System.Reactive.Concurrency;
using System.Reactive.Subjects;
using System.Windows.Input;
using Avalonia.Media;
using CrossPlot.Chart;
using CrossPlot.Services;
using CrossPlot.ViewModels;
using Microsoft.Reactive.Testing;

namespace CrossPlot.Tests;

/// <summary>
/// Геометрия полигонов (задача T9, история US-4, сценарии 1 и 2, требование Н6).
/// Случаи — из таблицы крайних случаев этапа 2: полигон A = (0;0)(4;0)(4;4)(0;4).
/// </summary>
public class PolygonGeometryTests
{
    private static readonly Vertex[] Square = [new(0, 0), new(4, 0), new(4, 4), new(0, 4)];


    /// <summary>Короткая запись вершины.</summary>
    private static Vertex V(double x, double y) => new(x, y);

    [Fact]
    public void Точка_на_границе_считается_внутри_снаружи_нет()
    {
        // Arrange
        PlotPoint[] points = [new(2, 2, 40), new(4, 2, 55), new(5, 5, 10)];

        // Act
        var inside = PolygonGeometry.PointsInside(points, Square);

        // Assert
        Assert.Equal([0, 1], inside);
    }

    [Theory]
    [InlineData(0, 0)]     // вершина
    [InlineData(2, 0)]     // середина нижнего ребра
    [InlineData(0, 3.7)]   // левое ребро
    [InlineData(4, 4)]     // противоположная вершина
    public void Граница_целиком_внутри(double x, double y)
    {
        // Arrange
        // Координаты на границе квадрата заданы в InlineData.

        // Act
        var contains = PolygonGeometry.Contains(Square, x, y);

        // Assert
        Assert.True(contains);
    }

    [Fact]
    public void Граница_наклонного_ребра_с_погрешностью_вычислений()
    {
        // Arrange
        Vertex[] triangle = [V(0, 0), V(0.3, 0.1), V(0, 0.7)];

        // Act
        // 0,1 + 0,2 = 0,30000000000000004 — точка лежит на ребре «на бумаге», а в числах чуть снаружи.
        var contains = PolygonGeometry.Contains(triangle, 0.1 + 0.2, 0.1);

        // Assert
        Assert.True(contains);
    }

    [Fact]
    public void Невыпуклый_полигон_выемка_снаружи()
    {
        // Arrange
        Vertex[] l = [V(0, 0), V(4, 0), V(4, 1), V(1, 1), V(1, 4), V(0, 4)];

        // Act
        var containsArm = PolygonGeometry.Contains(l, 0.5, 3);
        var containsNotch = PolygonGeometry.Contains(l, 3, 3);

        // Assert
        Assert.True(containsArm);
        Assert.False(containsNotch);
    }

    [Fact]
    public void Меньше_3_вершин_замкнуть_нельзя()
    {
        // Arrange
        Vertex[] draft = [V(5, 5), V(7, 5)];

        // Act
        var error = PolygonGeometry.CheckClose(draft);

        // Assert
        Assert.Equal("Нужно не меньше 3 вершин", error);
    }

    [Fact]
    public void Вершины_на_одной_прямой_замкнуть_нельзя()
    {
        // Arrange
        Vertex[] draft = [V(5, 5), V(6, 6), V(7, 7)];

        // Act
        var error = PolygonGeometry.CheckClose(draft);

        // Assert
        Assert.StartsWith("Вершины лежат на одной прямой", error);
    }

    [Fact]
    public void Вершина_внутри_другого_полигона_вложение()
    {
        // Arrange
        Vertex[] draft = [];
        var vertex = V(2, 2);

        // Act
        var error = PolygonGeometry.CheckNewVertex(draft, vertex);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void Вершина_в_углу_другого_полигона_касание()
    {
        // Arrange
        Vertex[] draft = [V(6, 6)];
        var vertex = V(4, 4);

        // Act
        var error = PolygonGeometry.CheckNewVertex(draft, vertex);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void Ребро_сквозь_другой_полигон_пересечение()
    {
        // Arrange
        // Вершины и рёбра проверяются только относительно своего контура.
        Vertex[] draft = [V(5, 1)];

        // Act
        var crossingError = PolygonGeometry.CheckNewVertex(draft, V(3, 3));
        var touchingError = PolygonGeometry.CheckNewVertex(draft, V(-1, 3));

        // Assert
        Assert.Null(crossingError);

        Assert.Null(touchingError);
    }

    [Fact]
    public void Ребро_вдоль_стороны_другого_полигона_касание()
    {
        // Arrange
        Vertex[] draft = [V(4, -2)];
        var vertex = V(4, 6);

        // Act
        var error = PolygonGeometry.CheckNewVertex(draft, vertex);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void Самопересечение_четвёртая_вершина_не_принята()
    {
        // Arrange
        Vertex[] draft = [V(5, 0), V(7, 2), V(7, 0)];

        // Act
        var error = PolygonGeometry.CheckNewVertex(draft, V(5, 2));

        // Assert
        Assert.Equal("Ребро пересекает сам рисуемый полигон", error);
    }

    [Fact]
    public void Ребро_назад_по_той_же_прямой_не_принято()
    {
        // Arrange
        Vertex[] draft = [V(5, 5), V(8, 5)];
        var vertex = V(6, 5);

        // Act
        var error = PolygonGeometry.CheckNewVertex(draft, vertex);

        // Assert
        Assert.NotNull(error);
    }

    [Fact]
    public void Повтор_вершины_не_принят()
    {
        // Arrange
        Vertex[] draft = [V(5, 5), V(8, 5)];
        var vertex = V(5, 5);

        // Act
        var error = PolygonGeometry.CheckNewVertex(draft, vertex);

        // Assert
        Assert.Equal("Вершина совпадает с уже поставленной", error);
    }

    [Fact]
    public void Нормальный_полигон_рядом_с_A_принимается_и_замыкается()
    {
        // Arrange
        var draft = new List<Vertex>();
        var vertexErrors = new List<string?>();

        // Act
        foreach (var v in new[] { V(5, 0), V(8, 0), V(8, 3), V(5, 3) })
        {
            vertexErrors.Add(PolygonGeometry.CheckNewVertex(draft, v));
            draft.Add(v);
        }
        var closingError = PolygonGeometry.CheckClose(draft);

        // Assert
        Assert.All(vertexErrors, error => Assert.Null(error));
        Assert.Null(closingError);
    }

    [Fact]
    public void Новый_полигон_вокруг_A_вложение_при_замыкании()
    {
        // Arrange
        Vertex[] around = [V(-1, -1), V(6, -1), V(6, 6), V(-1, 6)];

        // Act
        var error = PolygonGeometry.CheckClose(around);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void Замыкающее_ребро_пересекает_свой_полигон()
    {
        // Arrange
        // «Бантик» (5;0)(8;3)(8;0)(5;3): самопересечение ловится уже на четвёртой вершине.
        Vertex[] bow = [V(5, 0), V(8, 3), V(8, 0), V(5, 3)];

        // Act
        var vertexError = PolygonGeometry.CheckNewVertex(bow[..3], bow[3]);
        // Последнее ребро пересекает контур только при замыкании.
        var closeError = PolygonGeometry.CheckClose([V(5, 0), V(8, 0), V(5, 3), V(8, 3)]);

        // Assert
        Assert.NotNull(vertexError);

        // «Бантик» (5;0)(8;0)(5;3)(8;3): все вершины принимаются, а пересекает своё первое ребро только замыкание (8;3) → (5;0).
        Assert.Equal("Замыкающее ребро пересекает сам полигон", closeError);
    }

    [Fact]
    public void Замыкающее_ребро_касается_другого_полигона()
    {
        // Arrange
        Vertex[] draft = [V(4, 6), V(6, 6), V(6, -2), V(4, -2)];

        // Act
        var error = PolygonGeometry.CheckClose(draft);

        // Assert
        Assert.Null(error);
    }
}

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
        // Arrange
        PointRef[] expected = [new(1, 2, 2, 40, "A"), new(2, 4, 2, 55, "A")];

        // Act
        var rows = PolygonPointsService.Compute(Points, [A]);

        // Assert
        Assert.Equal(expected, rows);
    }

    [Fact]
    public void Без_полигонов_в_панели_все_точки()
    {
        // Arrange
        PlotPolygon[] polygons = [];

        // Act
        var rows = PolygonPointsService.Compute(Points, polygons);

        // Assert
        Assert.Equal([1, 2, 3], rows.Select(r => r.Number));
        Assert.All(rows, r => Assert.Equal("", r.Polygon));
    }

    [Fact]
    public void Список_приходит_после_затишья_50_мс_частые_изменения_склеиваются()
    {
        // Arrange
        var time = new TestScheduler();
        var service = new PolygonPointsService(time, time);
        var points = new BehaviorSubject<IReadOnlyList<PlotPoint>>(Points);
        var polygons = new BehaviorSubject<IReadOnlyList<PlotPolygon>>([]);
        var results = new List<IReadOnlyList<PointRef>>();
        using var _ = service.PointsInPolygons(points, polygons).Subscribe(results.Add);

        // Act
        time.AdvanceBy(TimeSpan.FromMilliseconds(20).Ticks);
        polygons.OnNext([A]);
        time.AdvanceBy(TimeSpan.FromMilliseconds(40).Ticks);
        var countBeforeQuietPeriod = results.Count;
        time.AdvanceBy(TimeSpan.FromMilliseconds(20).Ticks);

        // Assert
        // Срок отсчитывается от последнего изменения, а не от подписки.
        Assert.Equal(0, countBeforeQuietPeriod);
        var single = Assert.Single(results);
        Assert.Equal(2, single.Count);
    }

    [Fact]
    public void Удаление_полигона_во_время_расчёта_старый_список_до_панели_не_доходит()
    {
        // Arrange
        var time = new TestScheduler();
        var background = new TestScheduler(); // фоновый расчёт идёт, только когда мы «двигаем» его время
        var service = new PolygonPointsService(time, background);
        var points = new BehaviorSubject<IReadOnlyList<PlotPoint>>(Points);
        var polygons = new BehaviorSubject<IReadOnlyList<PlotPolygon>>([A]);
        var results = new List<IReadOnlyList<PointRef>>();
        using var _ = service.PointsInPolygons(points, polygons).Subscribe(results.Add);

        // Act
        time.AdvanceBy(TimeSpan.FromMilliseconds(60).Ticks);   // расчёт списка по A запущен, но ещё не закончен
        polygons.OnNext([]);                                   // а пользователь уже удалил A
        time.AdvanceBy(TimeSpan.FromMilliseconds(60).Ticks);   // запущен расчёт без полигонов
        background.Start();                                    // оба фоновых расчёта завершаются

        // Assert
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

    [Fact]
    public void Без_полигонов_сортировки_нет_и_панель_показывает_все_точки()
    {
        // Arrange
        const int expectedCount = 4;

        // Act
        var vm = PanelModel();

        // Assert
        Assert.Equal(expectedCount, vm.PanelRows.Count);
        Assert.False(((ICommand)vm.SortByCommand).CanExecute(PanelColumn.C));
        Assert.StartsWith("Все точки — 4", vm.PanelTitle);
    }

    [Fact]
    public async Task Сортировка_по_C_по_возрастанию_и_повторным_щелчком_по_убыванию()
    {
        // Arrange
        var vm = PanelModel();
        vm.Chart.Polygons = [A];

        // Act
        await vm.SortByCommand.Execute(PanelColumn.C);
        var ascendingNumbers = vm.PanelRows.Select(r => r.Number).ToArray();
        await vm.SortByCommand.Execute(PanelColumn.C);

        // Assert
        Assert.Equal([1, 2, 4], ascendingNumbers);
        Assert.Equal([4, 2, 1], vm.PanelRows.Select(r => r.Number));
        Assert.Contains("C ↓", vm.SortText);
    }

    [Fact]
    public async Task Копировать_кладёт_показанные_строки_как_CSV_номер_X_Y_C()
    {
        // Arrange
        var clipboard = new MemoryClipboardService();
        var vm = PanelModel(clipboard);
        vm.Chart.Polygons = [A];
        await vm.LoadPointsAsync([new(2, 2, 40), new(4, 2, 55)]);
        vm.Chart.Polygons = [A];

        // Act
        await vm.CopyPanelCommand.Execute();

        // Assert
        Assert.Equal("1;2;2;40\n2;4;2;55", clipboard.Text);   // пример из таблицы краёв
    }

    [Fact]
    public async Task Удаление_полигона_из_панели_возвращает_все_точки_и_сбрасывает_сортировку()
    {
        // Arrange
        var vm = PanelModel();
        vm.Chart.Polygons = [A];
        await vm.SortByCommand.Execute(PanelColumn.C);
        await vm.SortByCommand.Execute(PanelColumn.C);

        // Act
        await vm.DeletePolygonCommand.Execute(vm.Chart.Polygons[0]);

        // Assert
        Assert.Empty(vm.Chart.Polygons);
        Assert.Equal([1, 2, 3, 4], vm.PanelRows.Select(r => r.Number));
        Assert.Equal(PanelColumn.Number, vm.SortColumn);
    }

    [Fact]
    public async Task Панель_сворачивается_и_разворачивается()
    {
        // Arrange
        var vm = PanelModel();

        // Act
        await vm.TogglePanelCommand.Execute();
        var wasOpenAfterFirstToggle = vm.IsPanelOpen;
        await vm.TogglePanelCommand.Execute();

        // Assert
        Assert.False(wasOpenAfterFirstToggle);
        Assert.True(vm.IsPanelOpen);
    }

    [Fact]
    public void Перекрытие_вложение_и_общая_граница_дают_одну_строку_на_точку()
    {
        // Arrange
        var b = new PlotPolygon("B", [new(2, 0), new(6, 0), new(6, 4), new(2, 4)], Colors.Blue);
        var c = new PlotPolygon("C", [new(1, 1), new(2, 1), new(2, 2), new(1, 2)], Colors.Green);

        // Act
        var rows = PolygonPointsService.Compute([new(2, 1, 10), new(3, 3, 20), new(1, 1, 30), new(8, 8, 40)], [A, b, c]);

        // Assert
        Assert.Equal([1, 2, 3], rows.Select(row => row.Number));
        Assert.Equal(["A, B, C", "A, B", "A, C"], rows.Select(row => row.Polygon));
    }

    private sealed class ControlledService : IPolygonPointsService
    {
        public List<Subject<IReadOnlyList<PointRef>>> Requests { get; } = [];
        /// <summary>Создаёт управляемый поток ответа для каждого запроса, чтобы тест сам задавал порядок прихода результатов.</summary>
        public IObservable<IReadOnlyList<PointRef>> PointsInPolygons(IObservable<IReadOnlyList<PlotPoint>> points,
            IObservable<IReadOnlyList<PlotPolygon>> polygons)
        {
            var request = new Subject<IReadOnlyList<PointRef>>();
            Requests.Add(request);
            return request;
        }
    }

    [Fact]
    public void Отложенный_ответ_старого_набора_не_заменяет_строки_нового()
    {
        // Arrange
        var ui = new TestScheduler();
        var service = new ControlledService();
        using var model = new CrossPlotModel(service, ui);
        model.Points.Add(new(1, 1, 1));
        ui.AdvanceBy(1);
        var oldRequest = service.Requests[^1];
        oldRequest.OnNext([new(1, 1, 1, 1, "")]);
        ui.AdvanceBy(1);

        // Act
        model.Points[0] = new(2, 2, 2);
        oldRequest.OnNext([new(1, 99, 99, 99, "")]);
        ui.AdvanceBy(1);
        var rowsAfterStaleResponse = model.PointsInPolygons.ToArray();
        service.Requests[^1].OnNext([new(1, 2, 2, 2, "")]);
        ui.AdvanceBy(1);

        // Assert
        Assert.DoesNotContain(rowsAfterStaleResponse, row => row.X == 99);
        Assert.Equal(2, Assert.Single(model.PointsInPolygons).X);
    }
}

/// <summary>Проверяет работу режима полигона в модели окна.</summary>
public class PolygonDrawingTests
{
    [Fact]
    public async Task Выбор_цвета_и_режима_полигона_в_модели()
    {
        // Arrange
        var vm = new MainViewModel();

        // Act
        await vm.SetPolygonColorCommand.Execute(Colors.Blue);
        vm.IsPolygonMode = true;

        // Assert
        Assert.Equal(Colors.Blue, vm.Chart.PolygonColor);
        Assert.Equal(CrossPlotMode.Polygon, vm.Chart.Mode);
        Assert.False(vm.IsZoomMode);
    }

    /// <summary>Диалог-заглушка: «пользователь открыл» файл с двумя точками.</summary>
    private sealed class OneFileDialogs : Services.IFileDialogService
    {
        /// <summary>Отдаёт файл с точками (1; 2; 3) и (4; 5; 6).</summary>
        public Task<Stream?> OpenCsvAsync() => Task.FromResult<Stream?>(new MemoryStream("1;2;3\n4;5;6\n"u8.ToArray()));

        /// <summary>Сохранение в этих тестах не нужно: как будто диалог закрыли.</summary>
        public Task<Stream?> SaveCsvAsync() => Task.FromResult<Stream?>(null);
    }

    [Fact]
    public async Task Новый_файл_убирает_полигоны_старых_данных()
    {
        // Arrange
        var vm = new MainViewModel(new OneFileDialogs())
        {
            Chart = { Polygons = [new PlotPolygon("A", [new(0, 0), new(1, 0), new(0, 1)], Colors.Red)] },
        };

        // Act
        await vm.OpenCsvCommand.Execute();

        // Assert
        Assert.Empty(vm.Chart.Polygons);
    }
}
