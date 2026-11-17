using System;
using System.Diagnostics;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CrossPlot.Chart;
using CrossPlotControl = global::CrossPlot.Chart.CrossPlot;

namespace CrossPlot.Services;

/// <summary>
/// Замер нагрузки в настоящем окне (T21; US-6, сценарий 3; US-7, сценарии 1–2): запуск с ключом <c>--нагрузка</c>.
/// 30 000 случайных точек, фоновый источник подаёт 1000 изменений в секунду через асинхронный вход графика,
/// счётчик <see cref="CrossPlotControl.RenderedFrames"/> даёт кадры в секунду самого графика. Итог — в журнал, затем выход.
/// </summary>
public static class LoadRun
{
    /// <summary>Ключ командной строки, включающий замер.</summary>
    public const string Switch = "--нагрузка";

    /// <summary>Сколько точек на графике во время замера.</summary>
    public const int PointCount = 30_000;
    /// <summary>Сколько изменений точек в секунду подаёт источник.</summary>
    public const int ChangesPerSecond = 1000;

    private static readonly TimeSpan WarmUp = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Measure = TimeSpan.FromSeconds(10);

    /// <summary>Случайные точки: X и Y от 0 до 1000, C от 0 до 100.</summary>
    public static PlotPoint[] RandomPoints(int count, Random random) =>
        Enumerable.Range(0, count)
            .Select(_ => new PlotPoint(random.NextDouble() * 1000, random.NextDouble() * 1000, Math.Round(random.NextDouble() * 100, 1)))
            .ToArray();

    /// <summary>
    /// Источник изменений в пуле потоков: каждые 5 мс досылает столько изменений, сколько положено к этому моменту,
    /// — ровно <paramref name="perSecond"/> в секунду независимо от точности таймера. <paramref name="onSent"/> — на каждое отправленное.
    /// </summary>
    public static IObservable<PointChange> Changes(int count, int perSecond, Action onSent) =>
        Observable.Create<PointChange>(observer =>
        {
            var random = new Random();
            var watch = Stopwatch.StartNew();
            long sent = 0;
            return Observable.Interval(TimeSpan.FromMilliseconds(5)).Subscribe(_ =>
            {
                var due = (long)(watch.Elapsed.TotalSeconds * perSecond);
                for (; sent < due; sent++)
                {
                    observer.OnNext(new PointChange.Update(random.Next(count), RandomPoints(1, random)[0]));
                    onSent();
                }
            });
        });

    /// <summary>Запускает замер: точки, источник, прогрев, счёт кадров; итог — в журнал, затем <paramref name="exit"/>.</summary>
    public static async Task RunAsync(Window window, CrossPlotModel chart, IAppLog log, Action<string> status, Action exit)
    {
        chart.Points = RandomPoints(PointCount, new Random(1));
        await Task.Delay(TimeSpan.FromMilliseconds(500)); // окно разложилось и нарисовало первый кадр
        var plot = window.GetVisualDescendants().OfType<CrossPlotControl>().First();

        long sent = 0, rejected = 0;
        using var rejections = chart.Rejected.Subscribe(_ => rejected++);
        using var connection = chart.Connect(Changes(PointCount, ChangesPerSecond, () => System.Threading.Interlocked.Increment(ref sent)));
        status($"Замер нагрузки: {PointCount} точек, {ChangesPerSecond} изменений/с — прогрев…");

        await Task.Delay(WarmUp);
        var frames0 = plot.RenderedFrames;
        var sent0 = System.Threading.Interlocked.Read(ref sent);
        var watch = Stopwatch.StartNew();
        status("Замер нагрузки: идёт замер…");
        await Task.Delay(Measure);
        var frames = plot.RenderedFrames - frames0;
        var changes = System.Threading.Interlocked.Read(ref sent) - sent0;
        var seconds = watch.Elapsed.TotalSeconds;

        var line = $"Замер нагрузки: {PointCount} точек, подано изменений {changes} за {seconds:0.0} с ({changes / seconds:0}/с), " +
                   $"кадров графика {frames} — {frames / seconds:0.0} кадров/с, отклонено изменений {rejected}";
        log.Info(line);
        status(line);
        exit();
    }
}
