using System.Diagnostics;

namespace YtDm.Core;

/// <summary>
/// Действия верхнего уровня: разрешение инструментов, сборка прогонов заказа,
/// создание подпапок загрузок, запуск yt-dlp по одному процессу на предмет ×
/// ссылку (ошибка одного прогона не прерывает остальные). Порт логики старого
/// меню (пресеты и пути).
/// </summary>
public sealed class DownloadService(AppSettings settings)
{
    /// <summary>Папка загрузок: из настроек либо дефолтная системная.</summary>
    public string DownloadsDirectory => AppPaths.ResolveDownloadsDirectory(settings);

    /// <summary>
    /// Выполняет заказ для всех ссылок: по одному процессу yt-dlp на каждый
    /// предмет заказа × ссылку (последовательно).
    /// </summary>
    /// <param name="order">Заказ (артефакты, ссылки, параметры предметов).</param>
    /// <param name="onLine">Колбэк строк вывода yt-dlp (фоновые потоки!).</param>
    /// <param name="cancellationToken">Отмена — прерывает все прогоны.</param>
    /// <returns>Число прогонов с ненулевым кодом выхода (0 — все успешны).</returns>
    /// <exception cref="YtDmException">yt-dlp не найден.</exception>
    /// <exception cref="OperationCanceledException">Запрошена отмена.</exception>
    public async Task<int> RunAsync(
        DownloadOrder order,
        Action<string>? onLine = null,
        CancellationToken cancellationToken = default)
    {
        if (order.Urls.Count == 0)
        {
            throw new ArgumentException("Не передано ни одной ссылки.", nameof(order));
        }

        if (order.Items == OrderItems.None)
        {
            throw new ArgumentException("В заказе не выбрано ни одного предмета.", nameof(order));
        }

        var location = YtDlpLocator.Locate()
            ?? throw new YtDmException(
                "yt-dlp не найден. Ожидаемые места: каталог инструментов приложения " +
                $"({AppPaths.ToolsDirectory}) или tools\\ репозитория. Установите инструменты.");

        var runs = YtDlpArgsBuilder.BuildRuns(order, DownloadsDirectory);

        // Подпапки — только для выбранных предметов (смешанный заказ →
        // video\ audio\ subs\ thumbs\ по типам).
        foreach (var run in runs)
        {
            Directory.CreateDirectory(Path.Combine(DownloadsDirectory, run.Folder));
        }

        var failed = 0;
        foreach (var url in order.Urls)
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var run in runs)
            {
                // Заголовок прогона — чтобы в выводе было видно, какой
                // предмет сейчас скачивается (предметов может быть несколько).
                onLine?.Invoke($"=== {run.Title} ===");

                var args = new List<string>(run.Args) { url };
                var exitCode = await YtDlpRunner.RunAsync(
                    location.ExePath, args, onLine, location.ToolsDirectory, cancellationToken);

                if (exitCode != 0)
                {
                    failed++;
                }
            }
        }

        return failed;
    }

    /// <summary>
    /// Список доступных субтитров ссылки (<c>--list-subs --skip-download</c>)
    /// с фильтром по выбранному типу. Вывод не стримится в GUI — собирается
    /// в список и разбирается <see cref="SubsListParser"/>. Ошибки —
    /// исключением (пустой список — это «субтитров нет», не ошибка).
    /// </summary>
    /// <param name="url">Ссылка на видео.</param>
    /// <param name="kind">Тип субтитров: обычные, автоматические или оба.</param>
    /// <param name="cancellationToken">Отмена.</param>
    public async Task<IReadOnlyList<SubsLangInfo>> ListSubsAsync(
        string url,
        SubsKind kind,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new ArgumentException("Ссылка пуста.", nameof(url));
        }

        var location = YtDlpLocator.Locate()
            ?? throw new YtDmException(
                "yt-dlp не найден. Ожидаемые места: каталог инструментов приложения " +
                $"({AppPaths.ToolsDirectory}) или tools\\ репозитория. Установите инструменты.");

        // stdout и stderr читаются параллельно — добавляем под замком.
        var lines = new List<string>();
        var gate = new object();

        var exitCode = await YtDlpRunner.RunAsync(
            location.ExePath,
            ["--list-subs", "--skip-download", url],
            line => { lock (gate) { lines.Add(line); } },
            location.ToolsDirectory,
            cancellationToken);

        if (exitCode != 0)
        {
            throw new YtDmException(
                $"Не удалось получить список субтитров (код выхода yt-dlp {exitCode}).");
        }

        lock (gate)
        {
            return SubsListParser.Parse(lines, kind);
        }
    }

    /// <summary>Открывает папку загрузок в файловом менеджере (пункт 13 старого меню).</summary>
    public void OpenDownloadsFolder()
    {
        Directory.CreateDirectory(DownloadsDirectory);

        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo(DownloadsDirectory) { UseShellExecute = true });
        }
        else
        {
            Process.Start("xdg-open", DownloadsDirectory);
        }
    }
}