namespace YtDm.Core;

/// <summary>
/// Сборщик аргументов командной строки yt-dlp — перенос пресетов из старого
/// YT_MENU.bat. Порядок аргументов сохранён как в батнике. Ссылка добавляется
/// последним (её передаёт <see cref="DownloadService"/> — по одной на запуск).
/// </summary>
public static class YtDlpArgsBuilder
{
    /// <summary>
    /// Шаблон имени файла вывода: <c>&lt;папка загрузок&gt;\&lt;вид&gt;\%(title)s [%(id)s].%(ext)s</c>.
    /// В C# одинарные <c>%</c> (в .bat пишутся двойные — так разворачивает cmd).
    /// </summary>
    public static string OutputTemplate(string downloadsFolder, string outputKind) =>
        Path.Combine(downloadsFolder, outputKind, "%(title)s [%(id)s].%(ext)s");

    /// <summary>
    /// Имя подпапки загрузок для режима (video/audio/thumbs/subs); null у
    /// режимов-просмотров (ListFormats/ListSubs) — у них нет папки вывода.
    /// </summary>
    public static string? GetOutputKind(DownloadMode mode) => mode switch
    {
        DownloadMode.Video or DownloadMode.VideoWithSubs => "video",
        DownloadMode.Audio => "audio",
        DownloadMode.Thumb => "thumbs",
        DownloadMode.DownloadSubs => "subs",
        _ => null,
    };

    /// <summary>Собирает аргументы запуска (без пути к exe и без ссылки).</summary>
    public static List<string> Build(YtDlpOptions options, string downloadsFolder)
    {
        var args = new List<string>();

        switch (options.Mode)
        {
            case DownloadMode.ListFormats:
                // Список форматов: без --newline/--add-metadata (как в батнике)
                // и без -o — выходной папки у просмотра нет.
                args.Add("-F");
                return args; // ссылки добавит вызывающий

            case DownloadMode.ListSubs:
                // Показ субтитров: --list-subs перечисляет и обычные, и авто.
                // Для авто батник добавляет --write-auto-subs — сохраняем это
                // поведение (для типа «оба» флаг тоже безвреден).
                args.Add("--list-subs");
                if (options.Subs is SubsKind.Auto or SubsKind.Both)
                {
                    args.Add("--write-auto-subs");
                }
                args.Add("--skip-download");
                return args; // ссылки добавит вызывающий; -o не нужен

            default:
                args.Add("--newline");
                // Безопасные для Windows имена файлов (IDEAS #9): недопустимые
                // символы (например, «:» из названия видео) заменяются на «_».
                args.Add("--windows-filenames");
                break;
        }

        switch (options.Mode)
        {
            case DownloadMode.Video:
            case DownloadMode.VideoWithSubs:
                args.Add("-f");
                args.Add(VideoFormat(options.MaxHeight));
                if (options.Container is { } container)
                {
                    args.Add("--merge-output-format");
                    args.Add(container);
                }
                if (options.Mode == DownloadMode.VideoWithSubs)
                {
                    AddSubsArgs(args, options);
                    args.Add("--embed-subs");
                }
                args.Add("--add-metadata");
                break;

            case DownloadMode.Audio:
                if (options.AudioFormat is { } audioFormat)
                {
                    // С перекодированием: -x --audio-format ... --audio-quality 0 --embed-thumbnail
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
                    // «Как есть»: без -x, только bestaudio/best
                    args.Add("-f");
                    args.Add("bestaudio/best");
                    args.Add("--add-metadata");
                }
                break;

            case DownloadMode.Thumb:
                // Без --add-metadata — как в батнике.
                args.Add("--skip-download");
                args.Add("--write-thumbnail");
                if (options.ThumbFormat is { } thumbFormat)
                {
                    args.Add("--convert-thumbnails");
                    args.Add(thumbFormat);
                }
                break;

            case DownloadMode.DownloadSubs:
                // Без --add-metadata — как в батнике.
                args.Add("--skip-download");
                AddSubsArgs(args, options);
                break;
        }

        // До сюда доходят только режимы скачивания — у них папка вывода есть.
        args.Add("-o");
        args.Add(OutputTemplate(downloadsFolder, GetOutputKind(options.Mode)!));
        return args;
    }

    /// <summary>Пресет <c>-f</c> по высоте: максимум или <c>bestvideo[height&lt;=N]+bestaudio/...</c>.</summary>
    private static string VideoFormat(int? maxHeight) => maxHeight is int height
        ? $"bestvideo[height<={height}]+bestaudio/best[height<={height}]"
        : "bestvideo+bestaudio/best";

    /// <summary>Аргументы выбора субтитров: --write(-auto)-subs, --sub-langs, --sub-format.</summary>
    private static void AddSubsArgs(List<string> args, YtDlpOptions options)
    {
        switch (options.Subs)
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
        if (!string.IsNullOrWhiteSpace(options.SubLangs))
        {
            args.Add("--sub-langs");
            args.Add(options.SubLangs.Trim() + ",-live_chat");
        }

        args.Add("--sub-format");
        args.Add(options.SubFormat);
    }
}