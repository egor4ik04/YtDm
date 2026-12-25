namespace YtDm.Core;

/// <summary>
/// Артефакты заказа — что юзер хочет скачать по ссылке. Флаги: комбинации
/// свободные (например, аудио + субтитры без видео — валидный заказ).
/// Заменяет старый единый «режим» (DownloadMode): GUI собирает заказ из
/// галочек, сервис гоняет по одному процессу yt-dlp на предмет × ссылку.
/// </summary>
[Flags]
public enum OrderItems
{
    /// <summary>Ничего не выбрано — кнопка «Скачать» заблокирована.</summary>
    None = 0,

    /// <summary>Видео со звуком (+ встроенные субтитры, если они выбраны).</summary>
    Video = 1,

    /// <summary>Аудиофайл (отдельный прогон).</summary>
    Audio = 2,

    /// <summary>Субтитры отдельным файлом (когда видео не выбрано;
    /// с видео пишутся тем же прогоном — файл рядом с видео
    /// (<see cref="DownloadOrder.SubsInVideoFolder"/>) либо в subs\ плюс
    /// встроенные в видео).</summary>
    Subs = 4,

    /// <summary>Превью (миниатюра).</summary>
    Thumb = 8,
}

/// <summary>
/// Заказ на загрузку: список ссылок + набор артефактов + параметры предметов.
/// Параметры относятся ко всему заказу сразу (задел под плейлисты: опции
/// общие на весь плейлист).
/// </summary>
public sealed record DownloadOrder
{
    /// <summary>Ссылки. GUI передаёт одну; несколько — задел под плейлисты/CLI.</summary>
    public IReadOnlyList<string> Urls { get; init; } = [];

    /// <summary>Набор артефактов (отмеченные галочки).</summary>
    public required OrderItems Items { get; init; }

    /// <summary>
    /// Максимальная высота видео в пикселях (2160/1440/1080/720/480/360).
    /// null — максимальное доступное качество. Высота — верхняя граница:
    /// если точного значения нет, берётся ближайшее меньшее (без ошибки).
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

    /// <summary>
    /// Писать файл субтитров в папку с видео (<c>video\</c>) вместо
    /// <c>subs\</c>. Имеет смысл только когда видео и субтитры выбраны
    /// вместе; без видео субтитры всегда в <c>subs\</c>. По умолчанию true —
    /// галочка «В папку с видео» в разделе субтитров включена по умолчанию.
    /// </summary>
    public bool SubsInVideoFolder { get; init; } = true;

    /// <summary>
    /// Браузер, из которого yt-dlp берёт куки (<c>--cookies-from-browser</c>):
    /// имя строчными (edge/chrome/firefox/…). null — выключено (по умолчанию):
    /// опция заказа, включается явной галочкой. Нужна для возраст-ограниченных
    /// и приватных видео, где юзер залогинен в браузере.
    /// </summary>
    public string? CookiesBrowser { get; init; }
}