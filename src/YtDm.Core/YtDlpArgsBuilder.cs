using System.Globalization;

namespace YtDm.Core;

/// <summary>
/// Сборщик аргументов командной строки yt-dlp по предметам заказа. Каждый
/// предмет — отдельный прогон: <see cref="DownloadService"/> запускает по
/// одному процессу на предмет × ссылку. Комбинации (решения 21.12.2026):
/// видео + аудио → два файла (видео со звуком + аудиофайл отдельно);
/// видео + субтитры → один прогон с --write-subs --embed-subs (отдельный
/// файл рядом с видео либо в subs\ — галочка «В папку с видео» — плюс
/// встроенные в видео); смешанный заказ → подпапки по
/// типам (video\ audio\ subs\ thumbs\). Ссылка добавляется последней
/// (её передаёт вызывающий — по одной на прогон).
/// </summary>
public static class YtDlpArgsBuilder
{
    /// <summary>Один прогон: подпапка вывода, заголовок для вывода, аргументы (без ссылки).</summary>
    public sealed record Run(string Folder, string Title, List<string> Args);

    /// <summary>
    /// Шаблон имени файла вывода: <c>&lt;папка загрузок&gt;\&lt;папка предмета&gt;\%(title)s [%(id)s].%(ext)s</c>.
    /// В C# одинарные <c>%</c> (в .bat пишутся двойные — так разворачивает cmd).
    /// </summary>
    public static string OutputTemplate(string downloadsFolder, string folder) =>
        Path.Combine(downloadsFolder, folder, "%(title)s [%(id)s].%(ext)s");

    /// <summary>
    /// Прогоны заказа — по одному на каждый выбранный предмет. Субтитры
    /// отдельным прогоном только когда видео не выбрано: с видео субтитры
    /// пишутся тем же прогоном (файл рядом с видео либо в subs\ плюс
    /// встроенные в видео).
    /// </summary>
    public static IReadOnlyList<Run> BuildRuns(DownloadOrder order, string downloadsFolder) =>
        BuildRunsCore(order, sub => OutputTemplate(downloadsFolder, sub), noPlaylist: true);

    /// <summary>
    /// Прогоны режима плейлиста: для ОДНОГО элемента — все выбранные
    /// артефакты. Раскладка (а) общий пул:
    /// <c>playlists\&lt;имя&gt;\&lt;video|audio|subs|thumbs&gt;\NNN - %(title)s.%(ext)s</c>
    /// (префикс «NNN - » в именах файлов; ширина индекса — по числу
    /// элементов, минимум 2 разряда); раскладка (б) папка на элемент:
    /// <c>playlists\&lt;имя&gt;\&lt;NNN - название&gt;\%(title)s.%(ext)s</c> — все
    /// артефакты в корне папки элемента (галочка «В папку с видео»
    /// игнорируется — субтитры всегда в папке элемента). Аудио при выбранном
    /// видео — с суффиксом « (аудио)»: промежуточный файл аудио-прогона (-x)
    /// имеет имя исходного потока (как у видео), и при общем имени yt-dlp
    /// переиспользовал бы файл видео и удалял его после извлечения звука
    /// (баг 24.12.2026); без видео конфликт невозможен — имя остаётся
    /// чистым. В именах файлов нет [id] — индекс защищает от повторов.
    /// </summary>
    public static IReadOnlyList<Run> BuildPlaylistRuns(
        DownloadOrder order,
        string playlistFolder,
        PlaylistItem item,
        int indexWidth,
        bool perItemFolders)
    {
        Func<string, string> templateFor;
        if (perItemFolders)
        {
            var folder = Path.Combine(playlistFolder, ItemFolderName(item, indexWidth));
            // Аудио при выбранном видео — с суффиксом « (аудио)»:
            // промежуточный файл аудио-прогона (-x --audio-format ...) имеет
            // имя исходного потока (title.webm — то же имя, что и у видео),
            // поэтому при общем шаблоне yt-dlp переиспользовал файл видео и
            // удалял его после извлечения звука — видео пропадало (баг
            // 24.12.2026). Суффикс делает имена различимыми, а папка
            // элемента остаётся плоской: подпапка audio\ противоречила бы
            // опции «каждое видео в своей папке» (решение 24.12.2026).
            // Проверено эмпирически: видео, mp3 и аудио «как есть»
            // сосуществуют в корне папки, видео не тронуто.
            // Без видео конфликт невозможен — имя чистое.
            var audioTemplate = order.Items.HasFlag(OrderItems.Video)
                ? Path.Combine(folder, "%(title)s (аудио).%(ext)s")
                : Path.Combine(folder, "%(title)s.%(ext)s");
            templateFor = sub => sub == "audio"
                ? audioTemplate
                : Path.Combine(folder, "%(title)s.%(ext)s");
        }
        else
        {
            var prefix =
                $"{item.Index.ToString(CultureInfo.InvariantCulture).PadLeft(indexWidth, '0')} - ";
            templateFor = sub => Path.Combine(playlistFolder, sub, prefix + "%(title)s.%(ext)s");
        }

        return BuildRunsCore(order, templateFor, noPlaylist: false);
    }

    /// <summary>
    /// Имя папки элемента (раскладка б): «NNN - название» (санитизированное,
    /// пусто — id видео).
    /// </summary>
    public static string ItemFolderName(PlaylistItem item, int indexWidth) =>
        $"{item.Index.ToString(CultureInfo.InvariantCulture).PadLeft(indexWidth, '0')} - " +
        (PlaylistFolder.Sanitize(item.Title) ?? item.VideoId);

    /// <summary>Собирает прогоны по выбранным предметам (общее ядро режимов).</summary>
    /// <param name="noPlaylist">
    /// Режим «Видео»: <c>--no-playlist</c> во всех прогонах — смешанная ссылка
    /// (watch?v=X&amp;list=Y) не должна тянуть весь плейлист (дизайн 22.12.2026).
    /// В цикле плейлиста флажок не нужен: там прямые ссылки на видео.
    /// </param>
    private static IReadOnlyList<Run> BuildRunsCore(
        DownloadOrder order,
        Func<string, string> templateFor,
        bool noPlaylist)
    {
        var runs = new List<Run>();

        if (order.Items.HasFlag(OrderItems.Video))
        {
            runs.Add(new Run("video", "Видео", BuildVideo(order, templateFor, noPlaylist)));
        }

        if (order.Items.HasFlag(OrderItems.Audio))
        {
            runs.Add(new Run("audio", "Аудио", BuildAudio(order, templateFor, noPlaylist)));
        }

        if (order.Items.HasFlag(OrderItems.Subs) && !order.Items.HasFlag(OrderItems.Video))
        {
            runs.Add(new Run("subs", "Субтитры", BuildSubs(order, templateFor, noPlaylist)));
        }

        if (order.Items.HasFlag(OrderItems.Thumb))
        {
            runs.Add(new Run("thumbs", "Превью", BuildThumb(order, templateFor, noPlaylist)));
        }

        return runs;
    }

    /// <summary>
    /// Видео: качество (высота — верхняя граница) + контейнер; субтитры,
    /// если выбраны, — в том же прогоне (отдельный файл рядом с видео либо
    /// в subs\ плюс встроенные в видео: --write-subs --embed-subs).
    /// </summary>
    private static List<string> BuildVideo(
        DownloadOrder order,
        Func<string, string> templateFor,
        bool noPlaylist)
    {
        var args = BaseArgs(order, noPlaylist);

        args.Add("-f");
        args.Add(VideoFormat(order.MaxHeight));

        if (order.Container is { } container)
        {
            args.Add("--merge-output-format");
            args.Add(container);
        }

        if (order.Items.HasFlag(OrderItems.Subs))
        {
            AddSubsArgs(args, order);
            args.Add("--embed-subs");
        }

        args.Add("--add-metadata");
        args.Add("-o");
        args.Add(templateFor("video"));

        // Субтитры при видео — отдельным файлом (помимо встраивания в видео).
        // Штатный механизм yt-dlp: второй -o с типом subtitle: — прогон тот
        // же, докачки и ручных переносов нет. Сам yt-dlp пишет саб рядом с
        // видео (нужен для --embed-subs), встраивает его в видео и сам
        // переносит файл по этому шаблону (MoveFiles); папку создаёт сам.
        // Галочка «В папку с видео» (вкл. по умолчанию): файл в video\ рядом
        // с видео; выключена — в subs\. Язык в шаблон не включаем — yt-dlp
        // сам дописывает .<lang> перед расширением (иначе при нескольких
        // языках файлы затрутся). В раскладке (б) templateFor игнорирует
        // папку — сабы всегда в папке элемента.
        if (order.Items.HasFlag(OrderItems.Subs))
        {
            var subsFolder = order.SubsInVideoFolder ? "video" : "subs";
            args.Add("-o");
            args.Add("subtitle:" + templateFor(subsFolder));
        }

        return args;
    }

    /// <summary>Аудио: перекодирование в выбранный формат либо «как есть» (bestaudio).</summary>
    private static List<string> BuildAudio(
        DownloadOrder order,
        Func<string, string> templateFor,
        bool noPlaylist)
    {
        var args = BaseArgs(order, noPlaylist);

        if (order.AudioFormat is { } audioFormat)
        {
            // С перекодированием: -x --audio-format ... --audio-quality 0 --embed-thumbnail.
            args.Add("-x");
            args.Add("--audio-format");
            args.Add(audioFormat);
            args.Add("--audio-quality");
            args.Add("0");
            args.Add("--add-metadata");
            args.Add("--embed-thumbnail");
        }
        else
        {
            // «Как есть»: без -x, только bestaudio/best.
            args.Add("-f");
            args.Add("bestaudio/best");
            args.Add("--add-metadata");
        }

        args.Add("-o");
        args.Add(templateFor("audio"));
        return args;
    }

    /// <summary>Субтитры отдельным файлом (когда видео не выбрано).</summary>
    private static List<string> BuildSubs(
        DownloadOrder order,
        Func<string, string> templateFor,
        bool noPlaylist)
    {
        var args = BaseArgs(order, noPlaylist);
        args.Add("--skip-download");
        AddSubsArgs(args, order);
        args.Add("-o");
        args.Add(templateFor("subs"));
        return args;
    }

    /// <summary>Превью: --write-thumbnail (+ конвертация, если выбрана).</summary>
    private static List<string> BuildThumb(
        DownloadOrder order,
        Func<string, string> templateFor,
        bool noPlaylist)
    {
        var args = BaseArgs(order, noPlaylist);
        args.Add("--skip-download");
        args.Add("--write-thumbnail");
        if (order.ThumbFormat is { } thumbFormat)
        {
            args.Add("--convert-thumbnails");
            args.Add(thumbFormat);
        }
        args.Add("-o");
        args.Add(templateFor("thumbs"));
        return args;
    }

    /// <summary>
    /// Аргументы, общие для всех прогонов скачивания (как в старом батнике).
    /// <paramref name="noPlaylist"/> — режим «Видео»: <c>--no-playlist</c>
    /// (смешанная ссылка не тянет плейлист; для прямой ссылки на видео —
    /// no-op). Куки из браузера (если выбраны в заказе) — <c>--cookies-from-
    /// browser</c>: нужны для возраст-ограниченных и приватных видео, где
    /// юзер залогинен в браузере; флаг попадает во все прогоны обоих режимов.
    /// </summary>
    private static List<string> BaseArgs(DownloadOrder order, bool noPlaylist)
    {
        var args = new List<string>
        {
            "--newline",
            // Безопасные для Windows имена файлов (IDEAS #9): недопустимые
            // символы (например, «:» из названия видео) заменяются на «_».
            "--windows-filenames",
        };
        if (noPlaylist)
        {
            args.Add("--no-playlist");
        }

        if (order.CookiesBrowser is { } cookiesBrowser)
        {
            args.Add("--cookies-from-browser");
            args.Add(cookiesBrowser);
        }

        return args;
    }

    /// <summary>
    /// Пресет <c>-f</c> по высоте: максимум или <c>bestvideo[height&lt;=N]+bestaudio/...</c>.
    /// Высота — верхняя граница: если точного значения нет, берётся ближайшее
    /// меньшее (проверено на yt-dlp 2026.12.18: запрошено 216p — взято 144p,
    /// без ошибки); vp9+opus мержится в mp4 штатно.
    /// </summary>
    private static string VideoFormat(int? maxHeight) => maxHeight is int height
        ? $"bestvideo[height<={height}]+bestaudio/best[height<={height}]"
        : "bestvideo+bestaudio/best";

    /// <summary>Аргументы выбора субтитров: --write(-auto)-subs, --sub-langs, --sub-format.</summary>
    private static void AddSubsArgs(List<string> args, DownloadOrder order)
    {
        switch (order.Subs)
        {
            case SubsKind.Auto:
                args.Add("--write-auto-subs");
                break;
            case SubsKind.Both:
                // Оба флага вместе yt-dlp принимает: обычные + авто-субтитры
                // (для языков, где есть ручные, авто не дублируются).
                args.Add("--write-subs");
                args.Add("--write-auto-subs");
                break;
            default:
                args.Add("--write-subs");
                break;
        }

        // Суффикс ,-live_chat дописывается автоматически (как в :choose_sub_langs батника).
        if (!string.IsNullOrWhiteSpace(order.SubLangs))
        {
            args.Add("--sub-langs");
            args.Add(order.SubLangs.Trim() + ",-live_chat");
        }

        args.Add("--sub-format");
        args.Add(order.SubFormat);
    }
}