namespace YtDm.Core;

/// <summary>
/// Разрешение путей приложения. Приложение не зависит от папки установки
/// и от репозитория: данные (настройки, инструменты) — в каталоге данных
/// юзера, загрузки — в системной папке загрузок (или выбранной юзером).
/// </summary>
public static class AppPaths
{
    private const string AppFolderName = "YtDm";

    /// <summary>Каталог данных юзера: настройки + инструменты (обновления НЕ трогают).</summary>
    public static string DataDirectory { get; } = ResolveDataDirectory();

    /// <summary>Каталог инструментов (yt-dlp, ffmpeg, deno) внутри каталога данных.</summary>
    public static string ToolsDirectory => Path.Combine(DataDirectory, "tools");

    /// <summary>Папка загрузок по умолчанию: <c>&lt;профиль юзера&gt;\Downloads\YtDm</c>.</summary>
    public static string DefaultDownloadsDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", AppFolderName);

    /// <summary>Итоговая папка загрузок: из настроек либо дефолтная.</summary>
    public static string ResolveDownloadsDirectory(AppSettings settings) =>
        string.IsNullOrWhiteSpace(settings.DownloadsFolder)
            ? DefaultDownloadsDirectory
            : settings.DownloadsFolder;

    private static string ResolveDataDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows: %AppData%\YtDm
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppFolderName);
        }

        // Linux/macOS: XDG data-каталог (по умолчанию ~/.local/share)
        var xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var basis = string.IsNullOrWhiteSpace(xdgDataHome)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share")
            : xdgDataHome;
        return Path.Combine(basis, AppFolderName);
    }
}