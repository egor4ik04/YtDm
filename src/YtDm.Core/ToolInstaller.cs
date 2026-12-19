using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace YtDm.Core;

/// <summary>
/// Ход установки инструментов в каталог юзера.
/// </summary>
/// <param name="Stage">Имя устанавливаемого инструмента (yt-dlp / deno / ffmpeg).</param>
/// <param name="Percent">Прогресс скачивания текущего инструмента (0–100).</param>
/// <param name="StepIndex">Номер текущего шага (начиная с 1).</param>
/// <param name="StepCount">Всего шагов установки.</param>
public sealed record ToolInstallProgress(string Stage, double Percent, int StepIndex, int StepCount);

/// <summary>
/// Bootstrap инструментов: скачивает yt-dlp (nightly), deno и ffmpeg из GitHub
/// Releases в каталог инструментов юзера (<see cref="AppPaths.ToolsDirectory"/>),
/// чтобы приложение не требовало ручной установки. По образцу старых
/// <c>setup.bat</c> / <c>setup.sh</c> из репозитория <c>yt-dlp-menu</c>:
/// те же источники, та же раскладка каталогов (<c>tools\yt-dlp</c>,
/// <c>tools\deno\bin</c>, <c>tools\ffmpeg\bin</c>), которую ожидает
/// <see cref="YtDlpRunner"/> при дополнении PATH.
/// </summary>
public static class ToolInstaller
{
    /// <summary>Имена устанавливаемых инструментов (порядок — для кнопок в настройках).</summary>
    public static readonly string[] AllTools = ["yt-dlp", "deno", "ffmpeg"];

    // Общий клиент (не пересоздаём на каждый запуск — экономим сокеты).
    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        // Таймаут с запасом: скачивание ffmpeg (~180 МБ) не должно обрываться
        // на медленном соединении; отмена — через диалог (кнопка «Закрыть»).
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("YtDm");
        return client;
    }

    /// <summary>
    /// Скачивает и устанавливает все инструменты. yt-dlp и deno обновляются
    /// всегда; ffmpeg пропускается, если уже установлен (чтобы не перекачивать
    /// ~90 МБ при повторном запуске).
    /// </summary>
    /// <param name="onProgress">
    /// Колбэк прогресса. Вызывается из фоновых потоков — GUI маршалится сам.
    /// </param>
    /// <param name="cancellationToken">Отмена.</param>
    /// <param name="toolsDirectory">
    /// Целевой каталог инструментов; по умолчанию — <see cref="AppPaths.ToolsDirectory"/>.
    /// (Параметр для тестов; юзерское приложение не передаёт.)
    /// </param>
    /// <exception cref="YtDmException">
    /// Unsupported architecture, or a download/extraction failure.
    /// </exception>
    public static async Task InstallAllAsync(
        Action<ToolInstallProgress> onProgress,
        CancellationToken cancellationToken = default,
        string? toolsDirectory = null)
    {
        var tools = toolsDirectory ?? AppPaths.ToolsDirectory;
        Directory.CreateDirectory(tools);

        var urls = ResolveUrls();
        var ext = OperatingSystem.IsWindows() ? ".exe" : "";

        // Шаги установки: yt-dlp и deno всегда; ffmpeg — только если его ещё
        // нет (чтобы не перекачивать ~90 МБ при повторном запуске).
        var steps = new List<(string Name, Func<Action<double>, CancellationToken, Task> Install)>();
        foreach (var name in new[] { "yt-dlp", "deno" })
        {
            if (BuildStep(name, tools, urls, ext, onlyIfMissing: false) is { } step)
            {
                steps.Add(step);
            }
        }
        if (BuildStep("ffmpeg", tools, urls, ext, onlyIfMissing: true) is { } ffmpeg)
        {
            steps.Add(ffmpeg);
        }

        var count = steps.Count;
        for (var i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (name, install) = steps[i];
            var index = i + 1;

            // Каждый шаг отчитывается процентом текущего файла; оборачиваем
            // в полную картину (имя + шаг + общее число шагов).
            await install(
                filePercent => onProgress(new ToolInstallProgress(name, filePercent, index, count)),
                cancellationToken);
        }
    }

    /// <summary>
    /// Устанавливает или обновляет один инструмент (кнопки в окне настроек).
    /// В отличие от <see cref="InstallAllAsync"/> ставится всегда, даже если
    /// уже установлен: явное действие юзера — это обновление.
    /// </summary>
    /// <param name="name">Имя инструмента: yt-dlp / deno / ffmpeg.</param>
    /// <param name="onProgress">Колбэк прогресса (фоновые потоки — GUI маршалится сам).</param>
    /// <param name="cancellationToken">Отмена.</param>
    /// <param name="toolsDirectory">Целевой каталог инструментов; по умолчанию — каталог юзера.</param>
    /// <exception cref="YtDmException">Неизвестное имя инструмента либо сбой загрузки.</exception>
    public static async Task InstallAsync(
        string name,
        Action<ToolInstallProgress> onProgress,
        CancellationToken cancellationToken = default,
        string? toolsDirectory = null)
    {
        var tools = toolsDirectory ?? AppPaths.ToolsDirectory;
        Directory.CreateDirectory(tools);

        var ext = OperatingSystem.IsWindows() ? ".exe" : "";
        var step = BuildStep(name, tools, ResolveUrls(), ext, onlyIfMissing: false)
            ?? throw new YtDmException($"Неизвестный инструмент: {name}.");

        await step.Install(
            percent => onProgress(new ToolInstallProgress(step.Name, percent, 1, 1)),
            cancellationToken);
    }

    /// <summary>
    /// Шаг установки одного инструмента; null — имя неизвестно либо инструмент
    /// уже установлен, а <paramref name="onlyIfMissing"/> задан.
    /// </summary>
    private static (string Name, Func<Action<double>, CancellationToken, Task> Install)? BuildStep(
        string name, string tools, ToolUrls urls, string ext, bool onlyIfMissing)
    {
        var ffmpegBin = Path.Combine(tools, "ffmpeg", "bin");
        return name switch
        {
            "yt-dlp" => ("yt-dlp", (percent, ct) => InstallPlainAsync(
                tools, Path.Combine(tools, "yt-dlp" + ext), urls.YtDlp, percent, ct)),
            "deno" => ("deno", (percent, ct) => InstallFromZipAsync(
                Path.Combine(tools, "deno", "bin"), "deno" + ext, urls.Deno, percent, ct)),
            "ffmpeg" when !onlyIfMissing || !File.Exists(Path.Combine(ffmpegBin, "ffmpeg" + ext)) =>
                ("ffmpeg", (percent, ct) => InstallFfmpegAsync(ffmpegBin, urls.Ffmpeg, ext, percent, ct)),
            _ => null,
        };
    }

    // ---- Источники (те же, что в setup.bat / setup.sh) ----

    private readonly record struct ToolUrls(string YtDlp, string Deno, string Ffmpeg);

    private static ToolUrls ResolveUrls()
    {
        const string ytdlpBase = "https://github.com/yt-dlp/yt-dlp-nightly-builds/releases/latest/download/";
        const string denoBase = "https://github.com/denoland/deno/releases/latest/download/";
        const string ffmpegBase = "https://github.com/yt-dlp/FFmpeg-Builds/releases/latest/download/";

        if (OperatingSystem.IsWindows())
        {
            return new ToolUrls(
                ytdlpBase + "yt-dlp.exe",
                denoBase + "deno-x86_64-pc-windows-msvc.zip",
                ffmpegBase + "ffmpeg-master-latest-win64-gpl.zip");
        }

        if (!OperatingSystem.IsLinux())
        {
            throw new YtDmException("Автоустановка инструментов поддерживается только в Windows и Linux.");
        }

        return RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => new ToolUrls(
                ytdlpBase + "yt-dlp_linux",
                denoBase + "deno-x86_64-unknown-linux-gnu.zip",
                ffmpegBase + "ffmpeg-master-latest-linux64-gpl.tar.xz"),
            Architecture.Arm64 => new ToolUrls(
                ytdlpBase + "yt-dlp_linux_aarch64",
                denoBase + "deno-aarch64-unknown-linux-gnu.zip",
                ffmpegBase + "ffmpeg-master-latest-linuxarm64-gpl.tar.xz"),
            _ => throw new YtDmException(
                $"Неподдерживаемая архитектура Linux: {RuntimeInformation.OSArchitecture}."),
        };
    }

    // ---- Установка отдельных инструментов ----

    /// <summary>Скачивает одиночный файл (yt-dlp) прямо в целевой путь.</summary>
    private static async Task InstallPlainAsync(
        string toolsDir, string destPath, string url, Action<double> onPercent, CancellationToken ct)
    {
        Directory.CreateDirectory(toolsDir);
        var tmp = destPath + ".tmp";
        try
        {
            await DownloadToFileAsync(url, tmp, onPercent, ct);
            File.Move(tmp, destPath, overwrite: true);
            MakeExecutable(destPath);
        }
        finally
        {
            TryDelete(tmp);
        }
    }

    /// <summary>Скачивает zip и распаковывает один бинарник в целевой каталог (deno).</summary>
    private static async Task InstallFromZipAsync(
        string destDir, string exeName, string url, Action<double> onPercent, CancellationToken ct)
    {
        Directory.CreateDirectory(destDir);
        var zip = Path.Combine(Path.GetTempPath(), "ytdm-" + exeName + ".zip");
        try
        {
            await DownloadToFileAsync(url, zip, onPercent, ct);

            var extractDir = Path.Combine(Path.GetTempPath(), "ytdm-extract-" + Guid.NewGuid().ToString("N"));
            try
            {
                ZipFile.ExtractToDirectory(zip, extractDir);
                var source = FindFile(extractDir, exeName)
                    ?? throw new YtDmException($"В архиве не найден {exeName}.");
                File.Copy(source, Path.Combine(destDir, exeName), overwrite: true);
                MakeExecutable(Path.Combine(destDir, exeName));
            }
            finally
            {
                TryDeleteDirectory(extractDir);
            }
        }
        finally
        {
            TryDelete(zip);
        }
    }

    /// <summary>Скачивает ffmpeg и кладёт ffmpeg+ffprobe в целевой каталог.</summary>
    private static async Task InstallFfmpegAsync(
        string destBinDir, string url, string ext, Action<double> onPercent, CancellationToken ct)
    {
        Directory.CreateDirectory(destBinDir);

        var isWindows = OperatingSystem.IsWindows();
        var archive = Path.Combine(Path.GetTempPath(), "ytdm-ffmpeg" + (isWindows ? ".zip" : ".tar.xz"));
        var extractDir = Path.Combine(Path.GetTempPath(), "ytdm-ffmpeg-extract-" + Guid.NewGuid().ToString("N"));
        try
        {
            await DownloadToFileAsync(url, archive, onPercent, ct);

            if (isWindows)
            {
                ZipFile.ExtractToDirectory(archive, extractDir);
            }
            else
            {
                await ExtractTarXzAsync(archive, extractDir, ct);
            }

            foreach (var name in new[] { "ffmpeg" + ext, "ffprobe" + ext })
            {
                var source = FindFile(extractDir, name)
                    ?? throw new YtDmException($"В архиве ffmpeg не найден {name}.");
                File.Copy(source, Path.Combine(destBinDir, name), overwrite: true);
                MakeExecutable(Path.Combine(destBinDir, name));
            }
        }
        finally
        {
            TryDelete(archive);
            TryDeleteDirectory(extractDir);
        }
    }

    // ---- Вспомогательные ----

    /// <summary>Скачивает URL в файл с прогрессом (0–100) и повторами.</summary>
    private static async Task DownloadToFileAsync(
        string url, string destPath, Action<double> onPercent, CancellationToken ct)
    {
        const int maxAttempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await Http.GetAsync(
                    url, HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();

                var total = response.Content.Headers.ContentLength ?? -1;
                await using var input = await response.Content.ReadAsStreamAsync(ct);
                await using var output = new FileStream(
                    destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

                var buffer = new byte[81920];
                long downloaded = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    downloaded += read;
                    if (total > 0)
                    {
                        onPercent(Math.Min(100.0, downloaded * 100.0 / total));
                    }
                }

                onPercent(100);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception) when (attempt < maxAttempts)
            {
                // Сетевая сбой/таймаут — повторяем (аналог curl --retry).
                await Task.Delay(1500 * attempt, ct);
            }
        }
    }

    /// <summary>Распаковывает tar.xz системным tar (в .NET нет встроенного xz).</summary>
    private static async Task ExtractTarXzAsync(string archivePath, string destDir, CancellationToken ct)
    {
        Directory.CreateDirectory(destDir);

        Process process;
        try
        {
            process = Process.Start(new ProcessStartInfo
            {
                FileName = "tar",
                ArgumentList = { "-xJf", archivePath, "-C", destDir, "--strip-components=1" },
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            }) ?? throw new YtDmException("Не удалось запустить tar.");
        }
        catch (Exception ex) when (ex is not YtDmException and not OperationCanceledException)
        {
            throw new YtDmException(
                "Для распаковки ffmpeg нужен архиватор tar. Установите tar и повторите.");
        }

        using (process)
        {
            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            if (process.ExitCode != 0)
            {
                var error = (await stderrTask).Trim();
                throw new YtDmException(
                    "Не удалось распаковать ffmpeg." + (error.Length > 0 ? $" {error}" : ""));
            }
        }
    }

    /// <summary>Ищет файл с указанным именем во всём дереве каталога.</summary>
    private static string? FindFile(string root, string name)
    {
        foreach (var file in Directory.EnumerateFiles(root, name, SearchOption.AllDirectories))
        {
            return file;
        }

        return null;
    }

    /// <summary>Делает файл исполняемым (ноль-эффект на Windows).</summary>
    private static void MakeExecutable(string path)
    {
        if (!OperatingSystem.IsWindows() && File.Exists(path))
        {
            File.SetUnixFileMode(path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Не удалось удалить временный файл — не критично.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Не удалось удалить временный каталог — не критично.
        }
    }
}