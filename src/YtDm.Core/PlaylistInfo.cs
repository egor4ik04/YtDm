namespace YtDm.Core;

/// <summary>
/// Тип ссылки по её форме (YouTube): одиночное видео, плейлист, смешанная
/// ссылка (watch?v=X&amp;list=Y) либо нераспознанная. Режим («Видео» /
/// «Плейлист») валидируется по этому типу: чистая ссылка «не того» режима —
/// ошибка (дизайн 22.12.2026).
/// </summary>
public enum LinkKind
{
    /// <summary>Не опознано как видео/плейлист YouTube — передаём как есть.</summary>
    Unknown,

    /// <summary>Одиночное видео (watch?v=X, youtu.be/X).</summary>
    Video,

    /// <summary>Чистая ссылка на плейлист (/playlist?list=Y).</summary>
    Playlist,

    /// <summary>
    /// Смешанная (watch?v=X&amp;list=Y): в режиме «Видео» — одно видео
    /// (--no-playlist), в режиме «Плейлист» — весь плейлист (ссылка
    /// нормализуется в /playlist?list=Y).
    /// </summary>
    Mixed,
}

/// <summary>
/// Итог прогона плейлиста: сколько видео скачано и сколько пропущено
/// (недоступные / с ошибкой). Итоговая строка: «Скачано X/N, пропущено Y».
/// </summary>
public sealed record PlaylistRunSummary(int Downloaded, int Skipped)
{
    /// <summary>
    /// Строки итогового отчёта (готовы к выводу в лог как есть): опции
    /// заказа + каждый прогон «элемент × артефакт» со статусом ✅/❌.
    /// Пустой список — отчёта нет (например, плейлист пуст).
    /// </summary>
    public IReadOnlyList<string> Report { get; init; } = [];
}

/// <summary>Один элемент плейлиста (из flat-экстракции).</summary>
/// <param name="Index">Позиция в плейлисте (playlist_index, с 1).</param>
/// <param name="VideoId">Идентификатор видео.</param>
/// <param name="Title">Название видео.</param>
/// <param name="Duration">Длительность в секундах либо null (NA/неизвестно).</param>
public sealed record PlaylistItem(int Index, string VideoId, string Title, string? Duration);

/// <summary>
/// Проанализированный плейлист: нормализованная ссылка, id, название и
/// элементы. Анализ — ленивый (при запуске скачки), кэшируется в память.
/// </summary>
/// <param name="Url">Нормализованная ссылка (/playlist?list=Y для YouTube).</param>
/// <param name="Id">Идентификатор плейлиста (из параметра list; пусто — не извлечён).</param>
/// <param name="Title">Название плейлиста (пусто — нет в выводе; тогда заглушка с датой).</param>
/// <param name="Items">Элементы плейлиста (пустой плейлист — ошибка анализа).</param>
public sealed record PlaylistInfo(string Url, string Id, string Title, IReadOnlyList<PlaylistItem> Items);

/// <summary>
/// Разбор формы ссылки: видео / плейлист / смешанная / неизвестно. Знает только
/// форму YouTube-ссылок (watch, /playlist, youtu.be, параметр list); прочие
/// адреса (другие платформы, страницы каналов) — Unknown и передаются
/// yt-dlp как есть.
/// </summary>
public static class LinkClassifier
{
    // Хосты YouTube с формой ссылок watch/playlist (остальные пути — Unknown).
    private static readonly string[] YouTubeHosts =
    [
        "youtube.com",
        "www.youtube.com",
        "m.youtube.com",
        "music.youtube.com",
        "youtube-nocookie.com",
    ];

    /// <summary>Определяет тип ссылки по её форме.</summary>
    public static LinkKind Classify(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return LinkKind.Unknown;
        }

        var host = uri.Host.ToLowerInvariant();
        if (host == "youtu.be")
        {
            // youtu.be/<id> — всегда одиночное видео.
            return LinkKind.Video;
        }

        if (!YouTubeHosts.Contains(host))
        {
            return LinkKind.Unknown;
        }

        var query = ParseQuery(uri.Query);
        var path = uri.AbsolutePath.TrimEnd('/').ToLowerInvariant();
        var hasVideo = query.TryGetValue("v", out var v) && v.Length > 0;
        var hasList = query.TryGetValue("list", out var l) && l.Length > 0;

        return path switch
        {
            "/watch" => hasVideo && hasList ? LinkKind.Mixed : hasVideo ? LinkKind.Video : LinkKind.Unknown,
            "/playlist" => hasList ? LinkKind.Playlist : LinkKind.Unknown,
            _ => LinkKind.Unknown,
        };
    }

    /// <summary>
    /// Идентификатор плейлиста из параметра <c>list</c> (для маркера папки и
    /// нормализации); null — если ссылки нет или хост не YouTube.
    /// </summary>
    public static string? ExtractPlaylistId(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (!YouTubeHosts.Contains(uri.Host.ToLowerInvariant()))
        {
            return null;
        }

        return ParseQuery(uri.Query).TryGetValue("list", out var list) && list.Length > 0
            ? list
            : null;
    }

    /// <summary>
    /// Ошибка несоответствия типа ссылки выбранному режиму (null — всё годится):
    /// режим «Видео» + чистая ссылка на плейлист и наоборот. Смешанная ссылка
    /// годится в оба режима, Unknown передаётся yt-dlp как есть.
    /// </summary>
    public static string? ModeMismatchError(LinkKind kind, bool playlistMode) => (kind, playlistMode) switch
    {
        (LinkKind.Playlist, false) =>
            "Ссылка ведёт на плейлист. Переключи режим на «Плейлист».",
        (LinkKind.Video, true) =>
            "Ссылка ведёт на одиночное видео. Переключи режим на «Видео».",
        _ => null,
    };

    /// <summary>
    /// Ссылка на YouTube (хост youtube.com, любой его поддомен или youtu.be) —
    /// для таких плейлистов элементы скачиваются прямыми ссылками watch?v=id.
    /// </summary>
    public static bool IsYouTubeUrl(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        return host == "youtu.be" || host == "youtube.com" || host.EndsWith(".youtube.com", StringComparison.Ordinal);
    }

    /// <summary>
    /// Нормализует ссылку к виду плейлиста <c>/playlist?list=Y</c> (для
    /// смешанных ссылок и WL/LL-миксов); не-YouTube и ссылки без list —
    /// как есть.
    /// </summary>
    public static string NormalizeToPlaylistUrl(string url)
    {
        var trimmed = url.Trim();
        var id = ExtractPlaylistId(trimmed);
        return id is null ? trimmed : $"https://www.youtube.com/playlist?list={id}";
    }

    /// <summary>Разбирает строку запроса (?a=b&amp;c=d) в словарь (значения расформированы).</summary>
    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var key = Uri.UnescapeDataString(pair[..eq]);
            var value = Uri.UnescapeDataString(pair[(eq + 1)..]);
            result[key] = value;
        }

        return result;
    }
}