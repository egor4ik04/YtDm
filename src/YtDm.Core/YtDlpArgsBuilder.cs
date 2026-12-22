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
    public static IReadOnlyList<Run> BuildRuns(DownloadOrder order, string downloadsFolder)
    {
        var runs = new List<Run>();

        if (order.Items.HasFlag(OrderItems.Video))
        {
            runs.Add(new Run("video", "Видео", BuildVideo(order, downloadsFolder)));
        }

        if (order.Items.HasFlag(OrderItems.Audio))
        {
            runs.Add(new Run("audio", "Аудио", BuildAudio(order, downloadsFolder)));
        }

        if (order.Items.HasFlag(OrderItems.Subs) && !order.Items.HasFlag(OrderItems.Video))
        {
            runs.Add(new Run("subs", "Субтитры", BuildSubs(order, downloadsFolder)));
        }

        if (order.Items.HasFlag(OrderItems.Thumb))
        {
            runs.Add(new Run("thumbs", "Превью", BuildThumb(order, downloadsFolder)));
        }

        return runs;
    }

    /// <summary>
    /// Видео: качество (высота — верхняя граница) + контейнер; субтитры,
    /// если выбраны, — в том же прогоне (отдельный файл рядом с видео либо
    /// в subs\ плюс встроенные в видео: --write-subs --embed-subs).
    /// </summary>
    private static List<string> BuildVideo(DownloadOrder order, string downloadsFolder)
    {
        var args = BaseArgs();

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
        args.Add(OutputTemplate(downloadsFolder, "video"));

        // Субтитры при видео — отдельным файлом (помимо встраивания в видео).
        // Штатный механизм yt-dlp: второй -o с типом subtitle: — прогон тот
        // же, докачки и ручных переносов нет. Сам yt-dlp пишет саб рядом с
        // видео (нужен для --embed-subs), встраивает его в видео и сам
        // переносит файл по этому шаблону (MoveFiles); папку создаёт сам.
        // Галочка «В папку с видео» (вкл. по умолчанию): файл в video\ рядом
        // с видео; выключена — в subs\. Язык в шаблон не включаем — yt-dlp
        // сам дописывает .<lang> перед расширением (иначе при нескольких
        // языках файлы затрутся).
        if (order.Items.HasFlag(OrderItems.Subs))
        {
            var subsFolder = order.SubsInVideoFolder ? "video" : "subs";
            args.Add("-o");
            args.Add("subtitle:" + OutputTemplate(downloadsFolder, subsFolder));
        }

        return args;
    }

    /// <summary>Аудио: перекодирование в выбранный формат либо «как есть» (bestaudio).</summary>
    private static List<string> BuildAudio(DownloadOrder order, string downloadsFolder)
    {
        var args = BaseArgs();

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
        args.Add(OutputTemplate(downloadsFolder, "audio"));
        return args;
    }

    /// <summary>Субтитры отдельным файлом (когда видео не выбрано).</summary>
    private static List<string> BuildSubs(DownloadOrder order, string downloadsFolder)
    {
        var args = BaseArgs();
        args.Add("--skip-download");
        AddSubsArgs(args, order);
        args.Add("-o");
        args.Add(OutputTemplate(downloadsFolder, "subs"));
        return args;
    }

    /// <summary>Превью: --write-thumbnail (+ конвертация, если выбрана).</summary>
    private static List<string> BuildThumb(DownloadOrder order, string downloadsFolder)
    {
        var args = BaseArgs();
        args.Add("--skip-download");
        args.Add("--write-thumbnail");
        if (order.ThumbFormat is { } thumbFormat)
        {
            args.Add("--convert-thumbnails");
            args.Add(thumbFormat);
        }
        args.Add("-o");
        args.Add(OutputTemplate(downloadsFolder, "thumbs"));
        return args;
    }

    /// <summary>Аргументы, общие для всех прогонов скачивания (как в старом батнике).</summary>
    private static List<string> BaseArgs() =>
    [
        "--newline",
        // Безопасные для Windows имена файлов (IDEAS #9): недопустимые
        // символы (например, «:» из названия видео) заменяются на «_».
        "--windows-filenames",
    ];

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