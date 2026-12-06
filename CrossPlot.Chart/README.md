# CrossPlot.Chart

Библиотека кросс-плота для Avalonia 12 и ReactiveUI 26 на .NET 10. Контрол рисует точки X/Y с цветом по C, оси, цветовую шкалу, зум и полигоны. Точки хранятся в `ObservableCollection<PlotPoint>` модели графика.

## Подключение

```xml
<ProjectReference Include="../CrossPlot.Chart/CrossPlot.Chart.csproj" />
```

Зависимости проекта — Avalonia 12.1.5, Avalonia.Skia, ReactiveUI.Avalonia 12.1.6 и System.Reactive 7.0.0. При запуске Avalonia включите ReactiveUI.

```csharp
AppBuilder.Configure<App>()
    .UsePlatformDetect()
    .UseReactiveUI(_ => { });
```

## Коллекция точек

Создавайте модель и меняйте коллекцию из UI-потока. Контрол слушает `CollectionChanged`, поэтому изменения видны по ходу добавления и удаления.

```csharp
var chart = new CrossPlotModel();
chart.Points.Add(new PlotPoint(1, 2, 30));
chart.Points.Add(new PlotPoint(3, 4, 90));
chart.Points.RemoveAt(0);
```

```xml
<chart:CrossPlot Points="{Binding Chart.Points}"
                 XRange="{Binding Chart.XRange}" YRange="{Binding Chart.YRange}"
                 XTitle="{Binding Chart.XTitle}" YTitle="{Binding Chart.YTitle}"
                 Mode="{Binding Chart.Mode}" Polygons="{Binding Chart.Polygons}"
                 PolygonColor="{Binding Chart.PolygonColor}"
                 ColorScale="{Binding Chart.ColorScale}" />
```

Можно заменить всю коллекцию через `Chart.Points`, например после проверки CSV. Прежние `Source`, `NotifyChanged` и `Frame` заменены этой привязкой.

## Значения точек

`PlotPoint.Normalize()` сохраняет X/Y и возвращает C к нулю, если конечное значение выходит за диапазон 0–100. Значения 0 и 100 сохраняются. NaN и бесконечность вызывают ошибку. Приложение нормализует точки при загрузке. `ColorScale.ColorAt` также возвращает цвет нуля для конечного C вне диапазона.

## Полигоны и панель

Разные контуры могут пересекаться, касаться и полностью вкладываться. Точка на границе считается внутри. Один контур должен иметь минимум три вершины, ненулевую площадь и не пересекать себя.

Контрол проверяет уникальность цвета при замыкании, затем предлагает свободный цвет следующего полигона. Правый щелчок выбирает последний созданный контур под указателем. Его можно удалить также из панели приложения.

`PointsInPolygons` содержит одну строку на точку, с номером по позиции в полном списке. Поле `Polygon` перечисляет имена через запятую в порядке создания. Точки вне всех контуров отсутствуют. Если полигонов нет, возвращаются все точки. Фоновый расчёт использует копию точек, устаревшие результаты отбрасываются при смене точек или полигонов.

## Остальные свойства

| Свойство | Поведение |
| --- | --- |
| `XRange`, `YRange` | `null` подбирает диапазон по данным, явное значение фиксирует ось |
| `ResetAxes()` | Возвращает автоматический подбор обеих осей |
| `XTitle`, `YTitle` | Изменяемые названия осей |
| `Mode` | Normal, Zoom или Polygon |
| `PolygonColor` | Цвет нового контура |
| `ColorScale` | Градиент с 1–10 редактируемыми опорами |

Время и UI-планировщик внедряются в модель и сервисы. `TestScheduler` позволяет проверять порядок событий, а Avalonia.Headless — реальную привязку и рендер. Контрол сохраняет возможность статически рисовать список через `Points`; приложение использует `Frame`.
