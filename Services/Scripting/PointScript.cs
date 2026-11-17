using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CrossPlot.Chart;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Scripting;

namespace CrossPlot.Services.Scripting;

/// <summary>
/// Переменные, которые видит скрипт пересчёта: x, y, c — точка до пересчёта; Point(x, y, c) — собрать новую точку.
/// Имена с маленькой буквы — как в формулах, чтобы скрипт читался как запись «x' = x + 1».
/// </summary>
public sealed class ScriptGlobals
{
#pragma warning disable IDE1006 // имена с маленькой буквы нарочно: так скрипт похож на формулу
    public double x;
    public double y;
    public double c;
#pragma warning restore IDE1006

    /// <summary>Токен отмены; проверка вставляется в каждый цикл скрипта автоматически.</summary>
    public CancellationToken __ct;

    /// <summary>Новая точка — то, что скрипт возвращает.</summary>
    public PlotPoint Point(double x, double y, double c) => new(x, y, c);
}

/// <summary>Ошибка шага скрипта на конкретной точке: исключение или неправильный результат. Пересчёт пропускает точку и идёт дальше.</summary>
public class ScriptStepException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Шаг не уложился в предел времени. Это повод остановить весь пересчёт: скрипт, зависший на одной точке,
/// скорее всего зависнет и на остальных, а ждать по 2 с на каждой бессмысленно.
/// </summary>
public sealed class ScriptTimeoutException(string message, Exception? inner = null) : ScriptStepException(message, inner);

/// <summary>
/// Скомпилированный скрипт пересчёта одной точки (T12, US-5, сценарий 3).
/// Компилируется один раз в делегат; каждый шаг — не дольше <see cref="StepLimit"/>.
/// В каждый цикл скрипта вставляется проверка отмены, поэтому бесконечный цикл останавливается сам.
/// Скрипт без циклов, который просто долго ждёт (например, Thread.Sleep), по пределу времени бросается,
/// а его поток доработает в фоне — остановить чужой код без его согласия .NET не умеет.
/// Это не песочница безопасности: скрипт пишет сам пользователь на своей машине (см. запись решения, этап 3).
/// </summary>
public sealed class PointScript
{
    /// <summary>Шаблон, с которого начинает пользователь.</summary>
    public const string Template =
        """
        // x, y, c — точка до пересчёта (C от 0 до 100).
        // Верните новую точку: Point(новый x, новый y, новый c).
        // Доступны функции Math: Sin, Cos, Sqrt, Abs, Min, Max, Round …
        return Point(x + 1, y, c);
        """;

    /// <summary>Предел времени на одну точку по умолчанию.</summary>
    public static readonly TimeSpan DefaultStepLimit = TimeSpan.FromSeconds(2);

    private readonly ScriptRunner<PlotPoint> _run;

    /// <summary>Создаётся только через Compile: готовый скрипт и предел времени на одну точку.</summary>
    private PointScript(ScriptRunner<PlotPoint> run, TimeSpan stepLimit)
    {
        _run = run;
        StepLimit = stepLimit;
    }

    /// <summary>Сколько может длиться шаг для одной точки; дольше — ScriptTimeoutException.</summary>
    public TimeSpan StepLimit { get; }

    /// <summary>
    /// Компилирует скрипт. Возвращает либо скрипт, либо список ошибок вида «Строка 2: …» (номера строк — как у пользователя).
    /// Первая компиляция занимает около секунды (Roslyn прогревается) — вызывайте не из UI-потока.
    /// </summary>
    public static (PointScript? Script, IReadOnlyList<string> Errors) Compile(string code, TimeSpan? stepLimit = null)
    {
        var options = ScriptOptions.Default
            .WithReferences(typeof(PlotPoint).Assembly, typeof(Math).Assembly)
            .WithImports("System", "System.Linq", "System.Collections.Generic", "System.Math", "CrossPlot.Chart");

        // Сначала проверяем то, что написал пользователь, — чтобы номера строк в ошибках совпадали с его текстом.
        var userScript = CSharpScript.Create<PlotPoint>(code, options, typeof(ScriptGlobals));
        var errors = userScript.Compile()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(Describe)
            .ToArray();
        if (errors.Length > 0)
            return (null, errors);

        var guarded = CSharpScript.Create<PlotPoint>(InsertCancellationChecks(code), options, typeof(ScriptGlobals));
        return (new PointScript(guarded.CreateDelegate(), stepLimit ?? DefaultStepLimit), []);
    }

    /// <summary>
    /// Пересчитывает одну точку. Бросает <see cref="ScriptStepException"/> с понятным текстом, если скрипт упал,
    /// не уложился в предел времени или вернул неподходящую точку; <see cref="OperationCanceledException"/> — если пересчёт остановили.
    /// </summary>
    public async Task<PlotPoint> RunAsync(PlotPoint point, CancellationToken cancel)
    {
        using var step = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        step.CancelAfter(StepLimit);
        var globals = new ScriptGlobals { x = point.X, y = point.Y, c = point.C, __ct = step.Token };

        // Шаг идёт в своём потоке, а не в общем пуле: зависший скрипт (Sleep, цикл без проверок) держит только свой поток.
        // В общем пуле он отнимал бы потоки у таймеров — и у предела шага, и у Rx-конвейеров приложения
        // (на двух ядрах CI таймер предела из-за этого опаздывал на секунды). Мы не ждём шаг дольше предела в любом случае.
        var work = Task.Factory.StartNew(() => _run(globals, step.Token), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        PlotPoint result;
        try
        {
            result = await work.WaitAsync(StepLimit, cancel);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Abandon(work);
            throw; // пересчёт остановил пользователь — это не ошибка скрипта
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            Abandon(work);
            // Предел шага и «Стоп» могли сработать одновременно (при загруженном пуле потоков таймеры опаздывают).
            // Нажатый «Стоп» побеждает: пересчёт остановил пользователь, ошибки скрипта нет.
            if (cancel.IsCancellationRequested)
                throw new OperationCanceledException(cancel);
            // TimeoutException — шаг не уложился в предел; OperationCanceledException — сработала проверка в цикле скрипта.
            throw new ScriptTimeoutException($"Шаг скрипта дольше {StepLimit.TotalSeconds:0.#} с — пересчёт остановлен", ex);
        }
        catch (Exception ex)
        {
            throw new ScriptStepException($"Ошибка в скрипте: {ex.GetType().Name}: {ex.Message}", ex);
        }

        if (!double.IsFinite(result.X) || !double.IsFinite(result.Y) || !double.IsFinite(result.C))
            throw new ScriptStepException("Скрипт вернул не число (NaN или бесконечность)");
        if (result.C is < 0 or > 100)
            throw new ScriptStepException($"Скрипт вернул C = {result.C}, а C должно быть от 0 до 100");
        return result;
    }

    /// <summary>
    /// Прогрев Roslyn в фоне: первая компиляция в процессе медленная (1–3 с), последующие — доли секунды.
    /// Вызывается при запуске приложения, чтобы первое «Пересчитать» не ждало.
    /// </summary>
    public static Task WarmUpAsync() => Task.Run(() => Compile(Template));

    /// <summary>Брошенный шаг может доработать позже и упасть — его ошибку забираем, чтобы она не уронила приложение.</summary>
    private static void Abandon(Task work) =>
        _ = work.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);

    /// <summary>Текст ошибки компиляции для пользователя: «Строка N: сообщение компилятора».</summary>
    private static string Describe(Diagnostic d)
    {
        var line = d.Location.GetLineSpan().StartLinePosition.Line + 1;
        return $"Строка {line}: {d.GetMessage(System.Globalization.CultureInfo.CurrentUICulture)}";
    }

    /// <summary>Вставляет «__ct.ThrowIfCancellationRequested();» в начало тела каждого цикла.</summary>
    internal static string InsertCancellationChecks(string code)
    {
        var tree = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(kind: SourceCodeKind.Script));
        return new LoopGuard().Visit(tree.GetRoot()).ToFullString();
    }

    /// <summary>Переписывает код скрипта: в начало тела каждого цикла вставляет проверку отмены, чтобы «Стоп» прерывал даже бесконечный цикл.</summary>
    private sealed class LoopGuard : CSharpSyntaxRewriter
    {
        private static readonly StatementSyntax Check =
            SyntaxFactory.ParseStatement("__ct.ThrowIfCancellationRequested();");

        /// <summary>Тело цикла с проверкой отмены первой строкой; одиночный оператор оборачивается в блок { }.</summary>
        private static BlockSyntax Guard(StatementSyntax body) =>
            body is BlockSyntax block ? block.WithStatements(block.Statements.Insert(0, Check)) : SyntaxFactory.Block(Check, body);

        /// <summary>Цикл while: сначала обрабатываем вложенные циклы, затем вставляем проверку в его тело.</summary>
        public override SyntaxNode? VisitWhileStatement(WhileStatementSyntax node)
        {
            var visited = (WhileStatementSyntax)base.VisitWhileStatement(node)!;
            return visited.WithStatement(Guard(visited.Statement));
        }

        /// <summary>Цикл do … while: то же самое.</summary>
        public override SyntaxNode? VisitDoStatement(DoStatementSyntax node)
        {
            var visited = (DoStatementSyntax)base.VisitDoStatement(node)!;
            return visited.WithStatement(Guard(visited.Statement));
        }

        /// <summary>Цикл for: то же самое.</summary>
        public override SyntaxNode? VisitForStatement(ForStatementSyntax node)
        {
            var visited = (ForStatementSyntax)base.VisitForStatement(node)!;
            return visited.WithStatement(Guard(visited.Statement));
        }

        /// <summary>Цикл foreach: то же самое.</summary>
        public override SyntaxNode? VisitForEachStatement(ForEachStatementSyntax node)
        {
            var visited = (ForEachStatementSyntax)base.VisitForEachStatement(node)!;
            return visited.WithStatement(Guard(visited.Statement));
        }
    }
}
