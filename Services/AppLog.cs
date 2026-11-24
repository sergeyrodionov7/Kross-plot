using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace CrossPlot.Services;

/// <summary>
/// Журнал приложения: что загружено и выгружено, запуски и остановки пересчёта, ошибки скрипта по точкам.
/// Нужен, чтобы после долгого пересчёта (30 000 точек при 500 мс — около 4 ч) было видно, что происходило.
/// </summary>
public interface IAppLog
{
    /// <summary>Записать обычное событие: загрузка, выгрузка, запуск или остановка работы.</summary>
    void Info(string message);

    /// <summary>Записать ошибку: неверный файл, ошибка скрипта на точке, отклонённое изменение.</summary>
    void Error(string message);
}

/// <summary>
/// Журнал в файл: по строке на событие — «дата время [уровень] сообщение».
/// Ошибка записи в журнал (нет прав, диск полон) работу приложения не прерывает.
/// </summary>
public sealed class FileAppLog(string path) : IAppLog
{
    /// <summary>Где журнал лежит по умолчанию: …/AppData/Local/Cross-plot/cross-plot.log (на Linux и macOS — ~/.local/share/Cross-plot).</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cross-plot", "cross-plot.log");

    private readonly object _gate = new();

    public string FilePath { get; } = path;

    /// <summary>Пишет строку с уровнем «инфо».</summary>
    public void Info(string message) => Write("инфо", message);

    /// <summary>Пишет строку с уровнем «ошибка».</summary>
    public void Error(string message) => Write("ошибка", message);

    /// <summary>
    /// Добавляет в файл строку «дата время [уровень] сообщение». Папку создаёт при необходимости.
    /// Запись под замком: журнал пишут и UI-поток, и фоновые потоки.
    /// </summary>
    private void Write(string level, string message)
    {
        var line = $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} [{level}] {message}{Environment.NewLine}";
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.AppendAllText(FilePath, line);
            }
            catch (IOException)
            {
                // Журнал — вспомогательный: без него приложение должно работать дальше.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}

/// <summary>Журнал в памяти — для визуального редактора и тестов.</summary>
public sealed class MemoryAppLog : IAppLog
{
    private readonly object _gate = new();
    private readonly List<string> _lines = [];

    /// <summary>Снимок записанных строк в порядке появления.</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_gate)
                return _lines.ToArray();
        }
    }

    /// <summary>Добавляет строку «[инфо] сообщение».</summary>
    public void Info(string message)
    {
        lock (_gate)
            _lines.Add("[инфо] " + message);
    }

    /// <summary>Добавляет строку «[ошибка] сообщение».</summary>
    public void Error(string message)
    {
        lock (_gate)
            _lines.Add("[ошибка] " + message);
    }
}
