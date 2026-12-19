namespace YtDm.Core;

/// <summary>Найденный yt-dlp: путь к исполняемому файлу и каталог инструментов.</summary>
/// <param name="ExePath">Путь к исполняемому файлу yt-dlp.</param>
/// <param name="ToolsDirectory">
/// Каталог инструментов (для дополнения PATH: ffmpeg, deno) либо null,
/// если yt-dlp найден в системном PATH.
/// </param>
public sealed record YtDlpLocation(string ExePath, string? ToolsDirectory);

/// <summary>
/// Поиск yt-dlp. Порядок: каталог инструментов юзера (установленное приложение),
/// затем репозиторский <c>tools\</c> (режим разработки — поиск вверх от каталога
/// сборки), затем системный PATH.
/// </summary>
public static class YtDlpLocator
{
    private static string ExeName => OperatingSystem.IsWindows() ? "yt-dlp.exe" : "yt-dlp";

    /// <summary>Возвращает найденный yt-dlp либо null.</summary>
    public static YtDlpLocation? Locate()
    {
        foreach (var toolsDir in EnumerateToolsDirectories())
        {
            var candidate = Path.Combine(toolsDir, ExeName);
            if (File.Exists(candidate))
            {
                return new YtDlpLocation(candidate, toolsDir);
            }
        }

        var onPath = FindOnPath(ExeName);
        return onPath is null ? null : new YtDlpLocation(onPath, ToolsDirectory: null);
    }

    /// <summary>Каталоги инструментов для поиска: данные юзера, затем репозиторий.</summary>
    private static IEnumerable<string> EnumerateToolsDirectories()
    {
        yield return AppPaths.ToolsDirectory;

        var repoTools = FindRepoToolsDirectory();
        if (repoTools is not null)
        {
            yield return repoTools;
        }
    }

    /// <summary>
    /// Ищет <c>tools\</c> рядом с репозиторием (подъём от каталога сборки) —
    /// удобно при запуске из <c>bin\Debug</c> во время разработки.
    /// </summary>
    private static string? FindRepoToolsDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && dir is not null; i++, dir = dir.Parent)
        {
            var tools = Path.Combine(dir.FullName, "tools");
            if (Directory.Exists(tools))
            {
                return tools;
            }
        }

        return null;
    }

    /// <summary>Ищет исполняемый файл в системном PATH.</summary>
    private static string? FindOnPath(string exeName)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathVar))
        {
            return null;
        }

        foreach (var dir in pathVar.Split(Path.PathSeparator))
        {
            try
            {
                var candidate = Path.Combine(dir, exeName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // Некорректный каталог в PATH — пропускаем.
            }
        }

        return null;
    }
}