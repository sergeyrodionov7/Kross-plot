# KrossPlot.Chart — библиотека кросс-плота для Avalonia и ReactiveUI

Кросс-плот на 30 000 точек: точки X, Y с цветом по значению C (0…100), оси с масштабированием и зумом,
выделение точек полигонами, асинхронное изменение набора точек с любого потока. Avalonia 12, .NET 10, ReactiveUI.

| Что | Тип |
| --- | --- |
| Контрол графика | `CrossPlot` |
| Реактивная модель графика — источник правды | `CrossPlotModel : ReactiveObject` |
| Асинхронный вход точек | `CrossPlotModel.Connect(IObservable<PointChange>)` |
| Изменение точек | `PointChange.Replace / Add / Update / Remove / Hide / Show` и варианты `*Key` для постоянного ключа точки |
| Неизменяемый снимок | `CrossPlotModel.Snapshot` (`PointsSnapshot`: ключи и точки одного состояния) |
| Отказ по изменению | `PointChangeRejected` (поток `CrossPlotModel.Rejected`) |
| Точки в полигонах | `CrossPlotModel.PointsInPolygons` (`PointRef`: номер, X, Y, C, полигон) |

## Подключение

Библиотека поставляется проектом в репозитории (пакета NuGet нет). В своём решении:

```xml
<ProjectReference Include="..\KrossPlot.Chart\KrossPlot.Chart.csproj" />
```

Зависимости библиотеки: Avalonia 12.1.5 и Avalonia.Skia, ReactiveUI.Avalonia 12.1.6 (ReactiveUI 26), System.Reactive 7.

При запуске приложения включите ReactiveUI для Avalonia:

```csharp
public static AppBuilder BuildAvaloniaApp() =>
    AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .UseReactiveUI(_ => { });   // using ReactiveUI.Avalonia;
```

## Модель и контрол

Модель представления держит `CrossPlotModel`, контрол привязывается к её свойствам. Контрол сам добавляет и удаляет
полигоны, меняет диапазоны осей (зум, ввод крайней подписи) и названия осей — эти свойства двусторонние,
изменения возвращаются в модель.

```csharp
public sealed class ChartViewModel : ReactiveObject, IDisposable
{
    public CrossPlotModel Chart { get; } = new();

    public ChartViewModel()
    {
        Chart.Points = [new PlotPoint(1, 2, 10), new PlotPoint(3, 4, 90)];
        // Любое свойство модели — поток: WhenAnyValue, без своих мостов.
        Chart.WhenAnyValue(x => x.PointsInPolygons).Subscribe(rows => Selected = rows.Count);
    }

    public int Selected { get; private set; }

    public void Dispose() => Chart.Dispose();
}
```

```xml
<Window xmlns:chart="using:KrossPlot.Chart" …>
  <chart:CrossPlot Points="{Binding Chart.Points}" HiddenPoints="{Binding Chart.HiddenPoints}"
                   Polygons="{Binding Chart.Polygons}" PolygonColor="{Binding Chart.PolygonColor}"
                   XRange="{Binding Chart.XRange}" YRange="{Binding Chart.YRange}"
                   XTitle="{Binding Chart.XTitle}" YTitle="{Binding Chart.YTitle}"
                   Mode="{Binding Chart.Mode}" ColorScale="{Binding Chart.ColorScale}" />
</Window>
```

| Свойство модели | Что значит |
| --- | --- |
| `Points` | точки; C — от 0 до 100 |
| `HiddenPoints` | номера точек (с 0), которые сейчас не рисуются |
| `Polygons` | готовые полигоны (не пересекаются и не вкладываются) |
| `XRange`, `YRange` | диапазоны осей; `null` — подобрать по данным; `ResetAxes()` — вернуть подбор |
| `XTitle`, `YTitle` | названия осей |
| `Mode` | что делает мышь: `Normal`, `Zoom` (прямоугольник), `Polygon` (рисование полигона) |
| `PolygonColor` | цвет следующего полигона |
| `ColorScale` | шкала цвета по C (по умолчанию радуга) |
| `PointsInPolygons` | только чтение: точки внутри полигонов; без полигонов — все точки. Считается в фоне, с затишьем 50 мс |

Свойства модели меняйте из UI-потока. Из других потоков точки подаются через `Connect`.

## Асинхронный вход точек

Источник — любой `IObservable<PointChange>`: расчёт, прибор, сеть. Подавать изменения можно с любого потока.

```csharp
IObservable<PointChange> changes = device.Readings          // поток из фонового потока
    .Select(r => (PointChange)new PointChange.Update(r.Index, new PlotPoint(r.X, r.Y, r.C)));

IDisposable connection = viewModel.Chart.Connect(changes);   // вызывать из UI-потока
viewModel.Chart.Rejected.Subscribe(r => log.Warn($"Изменение отклонено: {r.Reason}"));

// …
connection.Dispose();   // отключить этот источник: его ожидающие изменения отбрасываются
```

Как это работает:

- несколько источников могут быть подключены одновременно; их изменения объединяются и применяются пачкой в UI-потоке
  раз в кадр (16 мс): одна копия массива точек, одно уведомление, одна перерисовка;
- порядок внутри каждого источника сохраняется. Между одновременными источниками общий порядок равен порядку поступления
  в очередь; источники не блокируют UI-поток;
- номера точек — с 0, на момент применения изменения; `Remove` сдвигает номера следующих точек (и скрытых тоже);
- `PointKeys` — постоянные ключи точек: после удаления соседней точки ключи оставшихся не меняются. Используйте
  `UpdateKey`, `RemoveKey`, `HideKey` и `ShowKey`, когда работа выполняется асинхронно и номер может устареть;
- `Snapshot` — неизменяемая пара списков «ключи + точки», опубликованная для фонового чтения. После изменения модели
  появляется новый снимок; ранее полученный остаётся прежним;
- `Replace` заменяет весь набор и показывает скрытые точки — изменения до него в той же пачке не действуют;
- неверное изменение (номера нет, C вне 0…100, X/Y/C не число) не применяется и уходит в `Rejected` с причиной,
  остальные применяются;
- отключение закрывает только выбранный источник; уже поставленные в очередь изменения этого источника не применятся,
  остальные подключения продолжают работать;
- ошибка источника уходит в `Rejected` (`Change` = `null`) и закрывает только это подключение; применённые изменения остаются;
- источник, завершившийся штатно, закрывается после применения всех изменений, отправленных до завершения.

Часы кадров и UI-поток можно подменить (`new CrossPlotModel(pointsService, uiScheduler, frameScheduler)`):
в тестах — `TestScheduler` из Microsoft.Reactive.Testing, тогда кадры отсчитываются без настоящего ожидания.

## Производительность

30 000 точек рисуются одним вызовом Skia `DrawAtlas`. Замер в настоящем окне (Windows, Release, приложение-пример
с ключом `--нагрузка`): 30 000 точек и 1000 изменений в секунду через `Connect` — около 42 кадров графика в секунду,
изменения не теряются. `CrossPlot.RenderedFrames` — счётчик нарисованных кадров для своих замеров.

## Системы

- **Windows** — запуск и замеры проверены.
- **Linux** — сборка и все тесты проходят в CI (Ubuntu); путей и API, завязанных на Windows, нет; имена полигонов
  рисуются шрифтом с кириллицей, даже если системный шрифт без неё. Ручная проверка в окне — позже.
- **macOS** — собирается, не проверяется.

## Если пишете на ReactiveUI 26 впервые

- Команды возвращают `RxVoid` (а не `Unit` из Rx.NET): `ReactiveCommand<RxVoid, RxVoid>`.
- Не подключайте пространство имён `ReactiveUI.Primitives` целиком: в нём свои `Select`, `Where`, `Subscribe`, `Switch`,
  и вызовы Rx.NET становятся неоднозначными. Нужен только тип — псевдоним `using RxVoid = ReactiveUI.Primitives.RxVoid;`.
- `command.Execute()` — холодный поток: команда выполнится, только когда на него подпишутся (`await command.Execute()`).
- Планировщики ReactiveUI — свои (`ISequencer`); время в своих конвейерах (Throttle, Buffer) ведите на Rx.NET с `IScheduler`.
