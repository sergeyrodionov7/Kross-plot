namespace KrossPlot.Tests;

/// <summary>
/// Тесты, завязанные на настоящее время и пул потоков (предел шага скрипта 2 с, передача между потоками).
/// Остальные тестовые классы xUnit гоняет параллельно; под такой нагрузкой пул потоков занят,
/// таймеры срабатывают с опозданием в секунды — и тест падает не из-за кода, а из-за машины.
/// Поэтому эти классы идут отдельно, ни с чем не параллельно.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RealTimeCollection
{
    public const string Name = "Реальное время";
}
