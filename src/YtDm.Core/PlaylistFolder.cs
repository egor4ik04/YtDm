namespace YtDm.Core;

/// <summary>
/// Папка плейлиста: <c>&lt;загрузки&gt;\playlists\&lt;имя&gt;</c>. Имя —
/// санитизированное название плейлиста; нет названия — заглушка
/// «Плейлист &lt;yyyy-MM-dd&gt;». Коллизия с ДРУГИМ плейлистом (маркер
/// <c>.ytdm</c> с id внутри) — к имени дописывается « &lt;id&gt;», при
/// дальнейшей коллизии — счётчик «имя 2», «имя 3», …
/// </summary>
public static class PlaylistFolder
{
    /// <summary>Имя файла-маркера плейлиста в его папке (внутри — id плейлиста).</summary>
    public const string MarkerFileName = ".ytdm";

    /// <summary>Корневая папка плейлистов внутри загрузок.</summary>
    public const string RootFolderName = "playlists";

    /// <summary>
    /// Возвращает (создавая при необходимости) папку плейлиста и пишет маркер.
    /// Тот же плейлист (маркер совпал) — та же папка (повторный допуск не
    /// дублирует файлы); чужая папка с таким именем — «имя id» или счётчик.
    /// </summary>
    /// <param name="downloadsDirectory">Корень загрузок.</param>
    /// <param name="playlist">Проанализированный плейлист (название + id).</param>
    public static string ResolveFolder(string downloadsDirectory, PlaylistInfo playlist)
    {
        var root = Path.Combine(downloadsDirectory, RootFolderName);
        var baseName = PlaylistFolder.Sanitize(playlist.Title ?? "")
                         ?? $"Плейлист {DateTime.Now:yyyy-MM-dd}";

        // Маркер: id плейлиста, а если id нет (не-YouTube) — сама ссылка.
        var marker = playlist.Id is { Length: > 0 } id ? id : playlist.Url;

        var name = ResolveName(root, baseName, playlist.Id, marker);
        var path = Path.Combine(root, name);

        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, MarkerFileName), marker);
        return path;
    }

    /// <summary>
    /// Подбирает имя папки: базовое, если свободно или маркер наш; иначе
    /// «база id» (коллизия с другим плейлистом — дописываем id); иначе
    /// счётчик «база 2», «база 3», …
    /// </summary>
    private static string ResolveName(string root, string baseName, string? id, string marker)
    {
        var basePath = Path.Combine(root, baseName);
        if (IsSamePlaylist(basePath, marker) || IsFree(basePath))
        {
            return baseName;
        }

        if (id is { Length: > 0 })
        {
            var withId = $"{baseName} {id}";
            if (IsSamePlaylist(Path.Combine(root, withId), marker) || IsFree(Path.Combine(root, withId)))
            {
                return withId;
            }
        }

        for (var i = 2; i < 1000; i++)
        {
            var candidate = $"{baseName} {i}";
            if (IsSamePlaylist(Path.Combine(root, candidate), marker) ||
                IsFree(Path.Combine(root, candidate)))
            {
                return candidate;
            }
        }

        throw new YtDmException("Не удалось найти свободную папку для плейлиста.");
    }

    /// <summary>Папка плейлиста: существует и маркер внутри совпал.</summary>
    private static bool IsSamePlaylist(string path, string marker)
    {
        var markerPath = Path.Combine(path, MarkerFileName);
        return Directory.Exists(path) &&
               File.Exists(markerPath) &&
               string.Equals(File.ReadAllText(markerPath), marker, StringComparison.Ordinal);
    }

    /// <summary>Путь свободен: нет ни каталога, ни файла с таким именем.</summary>
    private static bool IsFree(string path) =>
        !Directory.Exists(path) && !File.Exists(path);

    /// <summary>
    /// Санитизация имени папки/файла для Windows: недопустимые символы
    /// (включая «:» из названий) — подчёркивания, обрезка пробелов и точек
    /// на концах; пусто — null (вызывной подставит заглушку).
    /// </summary>
    public static string? Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
        // Пробелы и точки на концах режем вперемешку («имя. .» → «имя»):
        // иначе после TrimEnd('.') остаётся хвостовой пробел — в Windows
        // такое имя папки недопустимо.
        var sanitized = new string(chars).Trim();
        while (sanitized.Length > 0 && (sanitized[^1] == '.' || char.IsWhiteSpace(sanitized[^1])))
        {
            sanitized = sanitized[..^1];
        }
        return sanitized.Length > 0 ? sanitized : null;
    }
}