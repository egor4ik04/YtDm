using System.Diagnostics;
using System.Text;

namespace YtDm.Core;

/// <summary>
/// Запуск yt-dlp как дочернего процесса: построчное чтение вывода (stdout +
/// stderr), отмена, код завершения. Вывод принудительно UTF-8 (<c>--encoding
/// utf-8</c> + <c>StandardOutputEncoding</c>). PATH дочернего процесса
/// дополняется каталогом инструментов — аналог <c>set
/// PATH=%TOOLS%;...</c> из старого батника.
/// </summary>
public static class YtDlpRunner
{
    /// <summary>Запускает yt-dlp и ждёт завершения; возвращает код выхода.</summary>
    /// <param name="exePath">Путь к исполняемому файлу yt-dlp.</param>
    /// <param name="arguments">Аргументы командной строки (без exe).</param>
    /// <param name="onLine">
    /// Колбэк на каждую строку вывода. Вызывается из фоновых потоков —
    /// GUI-код должен сам маршалиться в UI-поток.
    /// </param>
    /// <param name="toolsDirectory">
    /// Каталог инструментов (ffmpeg/deno); если задан — кладётся в начало PATH
    /// дочернего процесса и выставляется DENO_INSTALL.
    /// </param>
    /// <param name="cancellationToken">Отмена: убивает процесс и бросает OperationCanceledException.</param>
    public static async Task<int> RunAsync(
        string exePath,
        IReadOnlyList<string> arguments,
        Action<string>? onLine = null,
        string? toolsDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        // Принудительный UTF-8 в выводе yt-dlp (--encoding). Frozen-exe из
        // yt-dlp-nightly-builds игнорирует PYTHONIOENCODING/PYTHONUTF8 (их не
        // учитывает загрузчик PyInstaller) и пишет stdout в системную кодовую
        // страницу — на машине с русской локалью это cp1251: кириллица
        // декодируется как U+FFFD, а символы вне кодовой страницы (кандзи,
        // кана) теряются совсем — yt-dlp кодирует вывод с errors='ignore'.
        // --encoding перебивает кодировку внутри yt-dlp (проверено эмпирически
        // на 2026.12.22 nightly: UTF-8 и кириллица, и CJK проходят целыми);
        // на имена файлов на диске опция не влияет. Аргумент — первым, до URL.
        psi.ArgumentList.Add("--encoding");
        psi.ArgumentList.Add("utf-8");

        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        // Страховка для не-frozen сборок yt-dlp (запуск из исходников): в
        // старом батнике для этого был chcp 65001.
        psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

        if (!string.IsNullOrWhiteSpace(toolsDirectory) && Directory.Exists(toolsDirectory))
        {
            // Аналог: set "PATH=%TOOLS%;%DENO_INSTALL%\bin;%TOOLS%\ffmpeg\bin;%PATH%"
            var extendedPath = string.Join(
                Path.PathSeparator,
                toolsDirectory,
                Path.Combine(toolsDirectory, "deno", "bin"),
                Path.Combine(toolsDirectory, "ffmpeg", "bin"),
                psi.EnvironmentVariables["PATH"]);
            psi.EnvironmentVariables["PATH"] = extendedPath;
            psi.EnvironmentVariables["DENO_INSTALL"] = Path.Combine(toolsDirectory, "deno");
        }

        using var process = new Process { StartInfo = psi };
        process.Start();

        // При отмене убиваем всё дерево процессов (yt-dlp может запускать ffmpeg).
        using var cancellation = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Процесс уже завершился — нечего убивать.
            }
        });

        // Оба потока читаем параллельно, иначе возможен взаимоблокировка буферов.
        var stdoutTask = ReadLinesAsync(process.StandardOutput, onLine);
        var stderrTask = ReadLinesAsync(process.StandardError, onLine);
        await Task.WhenAll(stdoutTask, stderrTask);

        await process.WaitForExitAsync(cancellationToken);
        return process.ExitCode;
    }

    private static async Task ReadLinesAsync(StreamReader reader, Action<string>? onLine)
    {
        string? line;
        while ((line = await reader.ReadLineAsync()) is not null)
        {
            onLine?.Invoke(line);
        }
    }
}