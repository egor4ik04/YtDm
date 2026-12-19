using System.Diagnostics;

namespace YtDm.Core;

/// <summary>
/// Состояние одного инструмента: найдено ли исполняемый файл и его версия.
/// </summary>
/// <param name="Name">Имя инструмента (yt-dlp / deno / ffmpeg).</param>
/// <param name="Installed">Найден ли исполняемый файл.</param>
/// <param name="Version">
/// Версия (первая строка вывода --version/-version); null — если версия
/// неизвестна (инструмент не найден либо не ответил).
/// </param>
public sealed record ToolStatus(string Name, bool Installed, string? Version);

/// <summary>
/// Состояние инструментов для раздела «Инструменты» в настройках: ищет
/// исполняемые файлы и читает версии (--version / -version). yt-dlp ищется
/// через <see cref="YtDlpLocator"/> (каталог юзера, репозиторий или PATH),
/// deno и ffmpeg — по известным путям каталога инструментов.
/// </summary>
public static class ToolStatuses
{
    /// <summary>Опрашивает все три инструмента (параллельно) и возвращает их состояние.</summary>
    public static async Task<IReadOnlyList<ToolStatus>> ReadAllAsync(CancellationToken cancellationToken = default)
    {
        var tools = AppPaths.ToolsDirectory;
        var ext = OperatingSystem.IsWindows() ? ".exe" : "";

        var queries = new (string Name, string? Path, string Arg)[]
        {
            ("yt-dlp", YtDlpLocator.Locate()?.ExePath, "--version"),
            ("deno", Path.Combine(tools, "deno", "bin", "deno" + ext), "--version"),
            ("ffmpeg", Path.Combine(tools, "ffmpeg", "bin", "ffmpeg" + ext), "-version"),
        };

        return await Task.WhenAll(queries.Select(q => QueryAsync(q.Name, q.Path, q.Arg, cancellationToken)));
    }

    private static async Task<ToolStatus> QueryAsync(string name, string? path, string arg, CancellationToken ct)
    {
        if (path is null || !File.Exists(path))
        {
            return new ToolStatus(name, Installed: false, Version: null);
        }

        var line = await QueryVersionAsync(path, arg, ct);
        return new ToolStatus(name, Installed: true, Version: ParseVersion(name, line));
    }

    /// <summary>Вычленяет версию из первой строки вывода (форматы у инструментов разные).</summary>
    private static string? ParseVersion(string name, string? firstLine)
    {
        if (string.IsNullOrWhiteSpace(firstLine))
        {
            return null;
        }

        var line = firstLine.Trim();
        return name switch
        {
            // «deno 2.5.1 (release, ...)» — версия второй токен.
            "deno" => line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 1 } parts
                ? parts[1]
                : line,
            // «ffmpeg version 7.1 Copyright ...» — токен после «version ».
            "ffmpeg" => line.Contains("version ")
                ? line.Split("version ")[1].Split(' ')[0]
                : line,
            // yt-dlp: первая строка целиком и есть версия (дата).
            _ => line,
        };
    }

    /// <summary>Запускает инструмент с --version и читает первую строку вывода; при сбое — null.</summary>
    private static async Task<string?> QueryVersionAsync(string exePath, string arg, CancellationToken ct)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = arg,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                },
            };
            process.Start();

            // Таймаут с запасом: зависший инструмент не должен подвешивать окно настроек.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));

            var firstLine = (await process.StandardOutput.ReadLineAsync(timeout.Token))?.Trim();
            await process.WaitForExitAsync(timeout.Token);
            return firstLine;
        }
        catch (Exception)
        {
            // Любой сбой опроса (таймаут, запуск, чтение) — версия неизвестна.
            return null;
        }
    }
}