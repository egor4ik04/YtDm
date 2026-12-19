namespace YtDm.Core;

/// <summary>
/// Параметры одного запуска yt-dlp (одно действие меню). <see cref="Urls"/> —
/// список ссылок: GUI передаёт одну; несколько — задел под будущий CLI.
/// </summary>
public sealed record YtDlpOptions
{
    /// <summary>Режим (пункт меню).</summary>
    public required DownloadMode Mode { get; init; }

    /// <summary>Ссылки. GUI передаёт одну; несколько — задел под будущий CLI.</summary>
    public IReadOnlyList<string> Urls { get; init; } = [];

    /// <summary>
    /// Максимальная высота видео в пикселях (2160/1440/1080/720/480/360).
    /// null — максимальное доступное качество.
    /// </summary>
    public int? MaxHeight { get; init; }

    /// <summary>Контейнер видео (mp4/mkv/webm); null — «как есть» (без --merge-output-format).</summary>
    public string? Container { get; init; }

    /// <summary>Формат аудио (mp3/m4a/wav/flac/opus); null — «как есть» (без перекодирования).</summary>
    public string? AudioFormat { get; init; }

    /// <summary>Формат превью (jpg/png/webp); null — «как есть» (без конвертации).</summary>
    public string? ThumbFormat { get; init; }

    /// <summary>Коды языков субтитров через запятую, без суффикса <c>,-live_chat</c>.</summary>
    public string SubLangs { get; init; } = "ru,en";

    /// <summary>Формат субтитров (srt/vtt/ttml/best).</summary>
    public string SubFormat { get; init; } = "best";

    /// <summary>Тип субтитров: обычные, автоматические или оба.</summary>
    public SubsKind Subs { get; init; } = SubsKind.Regular;
}