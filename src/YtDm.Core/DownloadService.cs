using System.Diagnostics;

namespace YtDm.Core;

/// <summary>
/// Действия верхнего уровня: разрешение инструментов, сборка аргументов,
/// создание папок загрузок, запуск yt-dlp по каждой ссылке. Порт логики
/// старого меню (пресеты и пути).
/// </summary>
public sealed class DownloadService(AppSettings settings)
{
    /// <summary>Папка загрузок: из настроек либо дефолтная системная.</summary>
    public string DownloadsDirectory => AppPaths.ResolveDownloadsDirectory(settings);

    /// <summary>
    /// Выполняет действие для всех ссылок последовательно (по одному процессу
    /// yt-dlp на ссылку: ошибка одной не прерывает остальные).
    /// </summary>
    /// <param name="options">Параметры действия (режим, ссылки, пресеты).</param>
    /// <param name="onLine">Колбэк строк вывода yt-dlp (фоновые потоки!).</param>
    /// <param name="cancellationToken">Отмена — прерывает все запуски.</param>
    /// <returns>Число Links с ненулевым кодом выхода (0 — все успешны).</returns>
    /// <exception cref="YtDmException">yt-dlp не найден.</exception>
    /// <exception cref="OperationCanceledException">Запрошена отмена.</exception>
    public async Task<int> RunAsync(
        YtDlpOptions options,
        Action<string>? onLine = null,
        CancellationToken cancellationToken = default)
    {
        if (options.Urls.Count == 0)
        {
            throw new ArgumentException("Не передано ни одной ссылки.", nameof(options));
        }

        var location = YtDlpLocator.Locate()
            ?? throw new YtDmException(
                "yt-dlp не найден. Ожидаемые места: каталог инструментов приложения " +
                $"({AppPaths.ToolsDirectory}) или tools\\ репозитория. Установите инструменты.");

        // У режимов-просмотров выходной папки нет — подпапки не создаём.
        if (YtDlpArgsBuilder.GetOutputKind(options.Mode) is not null)
        {
            EnsureDownloadFolders();
        }

        var failed = 0;
        foreach (var url in options.Urls)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var args = YtDlpArgsBuilder.Build(options, DownloadsDirectory);
            args.Add(url);

            var exitCode = await YtDlpRunner.RunAsync(
                location.ExePath, args, onLine, location.ToolsDirectory, cancellationToken);

            if (exitCode != 0)
            {
                failed++;
            }
        }

        return failed;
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

    /// <summary>Создаёт подпапки загрузок (аналог :ensure_dirs батника).</summary>
    private void EnsureDownloadFolders()
    {
        foreach (var kind in new[] { "video", "audio", "thumbs", "subs" })
        {
            Directory.CreateDirectory(Path.Combine(DownloadsDirectory, kind));
        }
    }
}