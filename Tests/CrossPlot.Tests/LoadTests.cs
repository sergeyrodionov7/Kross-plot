using System.Diagnostics;
using System.Reactive.Concurrency;
using System.Reactive.Subjects;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using CrossPlot.Chart;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;
using Microsoft.Reactive.Testing;
using ReactiveUI;

namespace CrossPlot.Tests;

/// <summary>
/// Нагрузка (T21; US-7, сценарии 1–2; US-6, сценарий 3): 30 000 точек и поток 1000 изменений в секунду
/// через асинхронный вход графика. Каждый кадр — применение пачки и настоящая отрисовка Skia в окне без экрана.
/// Кадры отсчитывают виртуальные часы, поэтому число изменений в пачке точное, а время на кадр — настоящее.
/// </summary>
[Collection(RealTimeCollection.Name)]
public class LoadTests
{
    private const int PointCount = 30_000;
    private const int ChangesPerSecond = 1000;
    private const int Frames = 120; // 2 с при 60 кадрах/с

    [AvaloniaFact]
    public void Тридцать_тысяч_точек_и_1000_изменений_в_секунду_изменения_дешевле_кадра_и_не_теряются()
    {
        var time = new TestScheduler();
        // Список точек для панели — как в приложении: с затишьем 50 мс и в фоне, не в UI-потоке.
        using var model = new CrossPlotModel(new PolygonPointsService(), ImmediateScheduler.Instance, time);
        var random = new Random(7);
        model.Points = Enumerable.Range(0, PointCount)
            .Select(_ => new PlotPoint(random.NextDouble() * 1000, random.NextDouble() * 1000, random.NextDouble() * 99))
            .ToArray();

        var plot = new CrossPlotControl();
        using var binding = model.WhenAnyValue(x => x.Points).Subscribe(p => plot.Points = p);
        using var hiddenBinding = model.WhenAnyValue(x => x.HiddenPoints).Subscribe(h => plot.HiddenPoints = h);
        var window = new Window { Width = 1200, Height = 800, Content = plot };
        window.Show();
        window.CaptureRenderedFrame(); // прогрев: первая отрисовка строит кэш штампов

        var source = new Subject<PointChange>();
        model.Connect(source);
        var perFrame = (int)(ChangesPerSecond * CrossPlotModel.Frame.TotalSeconds); // 16 изменений на кадр
        var updated = new HashSet<int>();
        var frameTimes = new List<double>();
        var applyTimes = new List<double>();
        var renderTimes = new List<double>();

        for (var frame = 0; frame < Frames; frame++)
        {
            // Изменения «приходят» в течение кадра: обновление значения (C = 100 — метка) и скрытие на время шага.
            for (var k = 0; k < perFrame; k++)
            {
                var index = random.Next(PointCount);
                updated.Add(index);
                source.OnNext(new PointChange.Hide(index));
                source.OnNext(new PointChange.Update(index, model.Points[index] with { C = 100 }));
                source.OnNext(new PointChange.Show(index));
            }

            var watch = Stopwatch.StartNew();
            time.AdvanceBy(CrossPlotModel.Frame.Ticks); // пачка применяется здесь, в «UI-потоке»
            var applied = watch.Elapsed.TotalMilliseconds;
            window.CaptureRenderedFrame();             // и кадр рисуется
            frameTimes.Add(watch.Elapsed.TotalMilliseconds);
            applyTimes.Add(applied);
            renderTimes.Add(watch.Elapsed.TotalMilliseconds - applied);
        }

        // Ни одно изменение не потерялось.
        Assert.All(updated, i => Assert.Equal(100, model.Points[i].C));
        Assert.Empty(model.HiddenPoints);

        // Для сравнения — перерисовка тех же 30 000 точек без изменений: сколько стоит сам кадр в окне без экрана.
        // Здесь Skia рисует программно и картинка вычитывается в память, поэтому абсолютные кадры/с тут не показательны:
        // их меряет запуск приложения с ключом --нагрузка в настоящем окне (≈ 42 кадра/с в Release).
        var idle = Stopwatch.StartNew();
        for (var i = 0; i < 20; i++)
        {
            plot.InvalidateVisual();
            window.CaptureRenderedFrame();
        }
        var redraw = idle.Elapsed.TotalMilliseconds / 20;
        var apply = applyTimes.Average();
        var frameTime = frameTimes.Average();
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"30 000 точек, {ChangesPerSecond} изменений/с: применение пачки {apply:0.0} мс, кадр с изменениями {frameTime:0.0} мс, " +
            $"перерисовка без изменений {redraw:0.0} мс, самый долгий кадр {frameTimes.Max():0.0} мс");

        // Проверяем цену самих изменений, а не абсолютную скорость машины.
        // На машинах CI (общие виртуалки, два ядра) время плавает — там замер только пишется в вывод.
        if (Environment.GetEnvironmentVariable("CI") is not null)
            return;
        // Применение пачки — малая доля кадра (бюджет кадра при 60 кадрах/с — 16 мс).
        Assert.True(apply < 5, $"применение пачки {apply:0.0} мс — дольше 5 мс");
        // Поток изменений удорожает кадр меньше чем вдвое по сравнению с перерисовкой тех же точек
        // (замеры: в 1,05–1,4 раза; основная доля — пересборка цветов и штампов для нового набора точек).
        Assert.True(frameTime < 2 * redraw, $"кадр с изменениями {frameTime:0.0} мс — больше двух перерисовок ({redraw:0.0} мс)");
    }
}
