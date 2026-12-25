using System.Diagnostics;
using System.Globalization;

namespace YtDm.Core;

/// <summary>
/// Действия верхнего уровня: разрешение инструментов, сборка прогонов заказа,
/// создание подпапок загрузок, запуск yt-dlp по одному процессу на предмет ×
/// ссылку (ошибка одного прогона не прерывает остальные). Порт логики старого
/// меню (пресеты и пути). Плюс режим плейлиста (0.2.0): анализ ссылки
/// (<see cref="AnalyzePlaylistAsync"/>) и цикл скачивания по элементам
/// (<see cref="RunPlaylistAsync"/>) с паузами, пропусками и статусом.
/// </summary>
public sealed class DownloadService(AppSettings settings)
{
    /// <summary>
    /// Разделитель полей flat-вывода <c>--print</c>. Выбран так, чтобы почти
    /// никогда не встречаться в названиях (проверено на yt-dlp 2026.12.18);
    /// если всё же встретится — название собирается из средних полей.
    /// </summary>
    private const string FlatDelimiter = "<|>";

    /// <summary>
    /// Шаблон flat-печатных полей: индекс, id, название, длительность,
    /// название плейлиста, число элементов. Первые два и последние три поля
    /// фиксированы; название — всё между ними (см. <see cref="ParseFlatLines"/>).
    /// </summary>
    private const string FlatPrintTemplate =
        "%(playlist_index)s" + FlatDelimiter + "%(id)s" + FlatDelimiter +
        "%(title)s" + FlatDelimiter + "%(duration)s" + FlatDelimiter +
        "%(playlist_title)s" + FlatDelimiter + "%(playlist_count)s";

    // Кэш анализа плейлиста: одна запись (последний URL → результат).
    // Повторный запуск того же плейлиста (и поиск субтитров у первого видео)
    // не гоняет yt-dlp заново.
    private string? _cachedPlaylistUrl;
    private PlaylistInfo? _cachedPlaylist;
    /// <summary>Папка загрузок: из настроек либо дефолтная системная.</summary>
    public string DownloadsDirectory => AppPaths.ResolveDownloadsDirectory(settings);

    /// <summary>
    /// Выполняет заказ для всех ссылок: по одному процессу yt-dlp на каждый
    /// предмет заказа × ссылку (последовательно).
    /// </summary>
    /// <param name="order">Заказ (артефакты, ссылки, параметры предметов).</param>
    /// <param name="onLine">Колбэк строк вывода yt-dlp (фоновые потоки!).</param>
    /// <param name="cancellationToken">Отмена — прерывает все прогоны.</param>
    /// <returns>Число прогонов с ненулевым кодом выхода (0 — все успешны).</returns>
    /// <exception cref="YtDmException">yt-dlp не найден.</exception>
    /// <exception cref="OperationCanceledException">Запрошена отмена.</exception>
    public async Task<int> RunAsync(
        DownloadOrder order,
        Action<string>? onLine = null,
        CancellationToken cancellationToken = default)
    {
        if (order.Urls.Count == 0)
        {
            throw new ArgumentException("Не передано ни одной ссылки.", nameof(order));
        }

        if (order.Items == OrderItems.None)
        {
            throw new ArgumentException("В заказе не выбрано ни одного предмета.", nameof(order));
        }

        var location = YtDlpLocator.Locate()
            ?? throw new YtDmException(
                "yt-dlp не найден. Ожидаемые места: каталог инструментов приложения " +
                $"({AppPaths.ToolsDirectory}) или tools\\ репозитория. Установите инструменты.");

        var runs = YtDlpArgsBuilder.BuildRuns(order, DownloadsDirectory);

        // Подпапки — только для выбранных предметов (смешанный заказ →
        // video\ audio\ subs\ thumbs\ по типам).
        foreach (var run in runs)
        {
            Directory.CreateDirectory(Path.Combine(DownloadsDirectory, run.Folder));
        }

        var failed = 0;
        foreach (var url in order.Urls)
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var run in runs)
            {
                // Заголовок прогона — чтобы в выводе было видно, какой
                // предмет сейчас скачивается (предметов может быть несколько).
                onLine?.Invoke($"=== {run.Title} ===");

                var args = new List<string>(run.Args) { url };
                var exitCode = await YtDlpRunner.RunAsync(
                    location.ExePath, args, onLine, location.ToolsDirectory, cancellationToken);

                if (exitCode != 0)
                {
                    failed++;
                }
            }
        }

        return failed;
    }

    /// <summary>
    /// Анализирует ссылку на плейлист: <c>--flat-playlist --print</c> —
    /// список элементов без скачивания (быстро даже для сотен видео).
    /// Смешанная ссылка нормализуется в <c>/playlist?list=Y</c> (flat-режим
    /// игнорирует <c>v</c> — проверено). Результат кэшируется: повторный
    /// вызов с тем же URL не запускает yt-dlp.
    /// </summary>
    /// <remarks>
    /// Код выхода yt-dlp при flat-анализе может быть ненулевым даже при
    /// валидном выводе (предупреждения о скрытых недоступных видео) — строки
    /// разбираются независимо от кода; ошибка — только если не удалось
    /// разобрать ни одного элемента (WL/LL, приватный плейлист и т.п.), и
    /// тогда сообщение включает ERROR-строки вывода.
    /// </remarks>
    /// <param name="url">Ссылка на плейлист (или смешанная ссылка).</param>
    /// <param name="cancellationToken">Отмена.</param>
    /// <exception cref="YtDmException">Плейлист не найден / доступ закрыт.</exception>
    public async Task<PlaylistInfo> AnalyzePlaylistAsync(
        string url,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new ArgumentException("Ссылка пуста.", nameof(url));
        }

        var normalized = LinkClassifier.NormalizeToPlaylistUrl(url);
        if (_cachedPlaylist is not null &&
            string.Equals(_cachedPlaylistUrl, normalized, StringComparison.Ordinal))
        {
            return _cachedPlaylist;
        }

        var location = YtDlpLocator.Locate()
            ?? throw new YtDmException(
                "yt-dlp не найден. Ожидаемые места: каталог инструментов приложения " +
                $"({AppPaths.ToolsDirectory}) или tools\\ репозитория. Установите инструменты.");

        var lines = new List<string>();
        var gate = new object();
        var exitCode = await YtDlpRunner.RunAsync(
            location.ExePath,
            ["--flat-playlist", "--print", FlatPrintTemplate, normalized],
            line => { lock (gate) { lines.Add(line); } },
            location.ToolsDirectory,
            cancellationToken);

        var items = ParseFlatLines(lines, out var playlistTitle);
        if (items.Count == 0)
        {
            var errors = lines
                .Where(l => l.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
                .Select(l => l.Trim())
                .Take(3)
                .ToList();
            var detail = errors.Count > 0
                ? string.Join(" ", errors)
                : $"код выхода yt-dlp {exitCode}";
            throw new YtDmException($"Не удалось проанализировать плейлист: {detail}");
        }

        var info = new PlaylistInfo(
            normalized,
            LinkClassifier.ExtractPlaylistId(normalized) ?? "",
            playlistTitle ?? "",
            items);

        _cachedPlaylist = info;
        _cachedPlaylistUrl = normalized;
        return info;
    }

    /// <summary>
    /// Скачивает плейлист: по элементу — все выбранные прогны заказа
    /// (видео → аудио → сабы → превью), затем следующий элемент. Элементы
    /// YouTube — прямыми ссылками <c>watch?v=id</c> (без повторной
    /// экстракции плейлиста на каждый прогон — критично для длинных
    /// плейлистов); не-YouTube — исходной ссылкой + <c>--playlist-items N</c>.
    /// Элемент с ошибкой — предупреждение в лог и продолжение; в конце —
    /// сводка «скачано X/M, пропущено Y» и итоговый отчёт (опции заказа +
    /// каждый прогон «элемент × артефакт» со статусом ✅/❌ —
    /// <see cref="PlaylistRunSummary.Report"/>).
    /// </summary>
    /// <param name="order">Заказ (одна ссылка — на плейлист; параметры — общие).</param>
    /// <param name="selection">
    /// Выбор элементов (0.2.1): скачиваются только выбранные; имена файлов
    /// и папки — по исходному номеру элемента, прогресс «видео i/M» и
    /// сводка — по числу выбранных M. <c>null</c> — весь плейлист.
    /// </param>
    /// <param name="onLine">Колбэк строк вывода yt-dlp (фоновые потоки!).</param>
    /// <param name="onStatus">
    /// Колбэк статуса («Плейлист «имя» — видео i/M, скачано X, пропущено Y»,
    /// отсчёт паузы с тем же прогрессом, «— готово: скачано X, пропущено Y»);
    /// фоновые потоки — GUI маралится сам.
    /// </param>
    /// <param name="cancellationToken">Отмена (прерывает и паузы).</param>
    /// <exception cref="YtDmException">Плейлист не найден / анализ не удался / выбор пуст.</exception>
    public async Task<PlaylistRunSummary> RunPlaylistAsync(
        DownloadOrder order,
        PlaylistSelection? selection,
        Action<string>? onLine = null,
        Action<string>? onStatus = null,
        CancellationToken cancellationToken = default)
    {
        if (order.Urls.Count != 1)
        {
            throw new ArgumentException(
                "Для плейлиста ожидается одна ссылка.", nameof(order));
        }

        if (order.Items == OrderItems.None)
        {
            throw new ArgumentException("В заказе не выбрано ни одного предмета.", nameof(order));
        }

        var playlist = await AnalyzePlaylistAsync(order.Urls[0], cancellationToken);
        var playlistFolder = PlaylistFolder.ResolveFolder(DownloadsDirectory, playlist);
        var location = YtDlpLocator.Locate()
            ?? throw new YtDmException(
                "yt-dlp не найден. Ожидаемые места: каталог инструментов приложения " +
                $"({AppPaths.ToolsDirectory}) или tools\\ репозитория. Установите инструменты.");

        // Элементы к скачиванию: выбор (0.2.1) либо весь плейлист. Имена
        // файлов и папок — по исходному номеру элемента (indexWidth ниже —
        // по полному плейлисту), прогресс и сводка — по их числу.
        var items = selection?.Select(playlist.Items) ?? playlist.Items;
        if (items.Count == 0)
        {
            throw new YtDmException("В выборке плейлиста не выбрано ни одного элемента.");
        }

        // Ширина индекса в именах файлов — по числу элементов плейлиста
        // (минимум 2 разряда: 5 элементов → «01»…«05», 198 → «001»…«198»).
        var indexWidth = Math.Max(2, playlist.Items.Count.ToString(CultureInfo.InvariantCulture).Length);
        var isYouTube = LinkClassifier.IsYouTubeUrl(playlist.Url);

        // Для статуса — имя папки плейлиста (всегда осмысленное:
        // санитизированное название либо заглушка «Плейлист <дата>»).
        var statusName = Path.GetFileName(playlistFolder);

        var downloaded = 0;
        var skipped = 0;

        // Строки итогового отчёта: каждый прогон «элемент × артефакт» с
        // его результатом — чтобы ошибки не терялись в общем потоке
        // вывода yt-dlp (отчёт собирается в конце, см. BuildRunReport).
        var reportRuns = new List<(int Index, string Title, string Artifact, bool Ok)>();

        for (var i = 0; i < items.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = items[i];

            // Статус элемента с накопительным прогрессом: сколько уже
            // обработано (скачано/пропущено) — виден всё время загрузки.
            var progress =
                $"видео {i + 1}/{items.Count}, " +
                $"скачано {downloaded}, пропущено {skipped}";
            onStatus?.Invoke($"Плейлист «{statusName}» — {progress}");

            // Пауза между видео (после первого не нужна): случайная из
            // [min; max], видна в статусе, отменяется.
            if (i > 0 && settings.PlaylistPauseMax > 0)
            {
                var min = Math.Max(0, settings.PlaylistPauseMin);
                var max = Math.Max(min, settings.PlaylistPauseMax);
                var seconds = Random.Shared.Next(min, max + 1);
                for (var remaining = seconds; remaining > 0; remaining--)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    onStatus?.Invoke(
                        $"Плейлист «{statusName}» — пауза {remaining} с, {progress}");
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                }

                // После паузы — снова статус элемента: при долгой загрузке
                // статус не должен оставаться на «пауза 1 с».
                onStatus?.Invoke($"Плейлист «{statusName}» — {progress}");
            }

            var runs = YtDlpArgsBuilder.BuildPlaylistRuns(
                order, playlistFolder, item, indexWidth, settings.PlaylistPerItemFolders);

            // Папки под артефакты — сразу (yt-dlp создаёт сам, но лучше
            // гарантированно; CreateDirectory идемпотентен). В раскладке
            // (б) все артефакты — в корне папки элемента (создаётся одна
            // папка); в раскладке (а) — папка типа в общем пуле.
            if (settings.PlaylistPerItemFolders)
            {
                Directory.CreateDirectory(
                    Path.Combine(
                        playlistFolder,
                        YtDlpArgsBuilder.ItemFolderName(item, indexWidth)));
            }
            else
            {
                foreach (var run in runs)
                {
                    Directory.CreateDirectory(Path.Combine(playlistFolder, run.Folder));
                }
            }

            // Ссылка на элемент: YouTube — прямая watch?v=id (без
            // --playlist-items: не экстрактировать плейлист каждый прогон);
            // прочие платформы — исходная ссылка + --playlist-items N.
            string itemUrl;
            List<string> extraArgs = [];
            if (isYouTube && item.VideoId.Length > 0)
            {
                itemUrl = $"https://www.youtube.com/watch?v={item.VideoId}";
            }
            else
            {
                itemUrl = playlist.Url;
                extraArgs.Add("--playlist-items");
                extraArgs.Add(item.Index.ToString(CultureInfo.InvariantCulture));
            }

            var anyRunOk = false;
            foreach (var run in runs)
            {
                onLine?.Invoke(
                    $"=== видео {i + 1}/{items.Count}: {item.Title} — {run.Title} ===");

                var args = new List<string>(run.Args);
                args.AddRange(extraArgs);
                args.Add(itemUrl);

                var exitCode = await YtDlpRunner.RunAsync(
                    location.ExePath, args, onLine, location.ToolsDirectory, cancellationToken);
                if (exitCode == 0)
                {
                    anyRunOk = true;
                }

                // Итоговый отчёт: статус каждого прогона отдельно (элемент
                // мог быть пропущен, хотя часть его артефактов скачалась).
                reportRuns.Add((item.Index, item.Title, run.Title, exitCode == 0));
            }

            if (anyRunOk)
            {
                downloaded++;
            }
            else
            {
                skipped++;
                // Исходный номер элемента — совпадает с префиксом имени
                // файла (пропущенный NNN виден в папке).
                onLine?.Invoke(
                    $"⚠ Видео {item.Index} пропущено (ошибка yt-dlp): {item.Title}");
            }
        }

        onStatus?.Invoke(
            $"Плейлист «{statusName}» — готово: скачано {downloaded}, пропущено {skipped}");
        return new PlaylistRunSummary(downloaded, skipped)
        {
            Report = BuildRunReport(order, reportRuns),
        };
    }

    /// <summary>Максимальная длина названия в строке отчёта (длиннее — «…»).</summary>
    private const int ReportTitleMaxLength = 48;

    /// <summary>
    /// Строки итогового отчёта прогона плейлиста: опции заказа (только
    /// выбранные предметы) + каждый прогон «элемент × артефакт» со статусом
    /// ✅/❌ + число прогонов. Отчёт отделён разделителями — ошибки видны,
    /// даже если вывод yt-dlp долго скроллился.
    /// </summary>
    internal static IReadOnlyList<string> BuildRunReport(
        DownloadOrder order,
        List<(int Index, string Title, string Artifact, bool Ok)> runs)
    {
        var lines = new List<string>
        {
            "",
            "====== Итоговый отчёт ======",
            FormatOrderOptions(order),
        };

        foreach (var (index, title, artifact, ok) in runs)
        {
            lines.Add($"[{index}] {ShortenTitle(title)} — {artifact}: {(ok ? "✅" : "❌")}");
        }

        var failed = runs.Count(run => !run.Ok);
        lines.Add(failed == 0
            ? $"Прогонов: {runs.Count} — все завершились успешно."
            : $"Прогонов: {runs.Count}, с ошибкой: {failed}.");
        lines.Add("====== Конец отчёта ======");
        return lines;
    }

    /// <summary>
    /// Опции заказа для отчёта: только выбранные предметы, параметры
    /// словами интерфейса (качество — верхняя граница, контейнер/формат —
    /// «как есть» либо выбранный). Если включены «Куки из браузера» —
    /// последняя часть «Куки — &lt;браузер&gt;» (опция всего заказа).
    /// </summary>
    internal static string FormatOrderOptions(DownloadOrder order)
    {
        var parts = new List<string>();

        if (order.Items.HasFlag(OrderItems.Video))
        {
            var quality = order.MaxHeight is { } height
                ? $"до {height}p"
                : "максимальное доступное";
            var container = order.Container is { } containerFormat
                ? $", контейнер {containerFormat.ToUpperInvariant()}"
                : "";
            parts.Add($"Видео — {quality}{container}");
        }

        if (order.Items.HasFlag(OrderItems.Audio))
        {
            var format = order.AudioFormat is { } audioFormat
                ? audioFormat.ToUpperInvariant()
                : "как есть";
            parts.Add($"Аудио — {format}");
        }

        if (order.Items.HasFlag(OrderItems.Subs))
        {
            var kind = order.Subs switch
            {
                SubsKind.Auto => "автоматические",
                SubsKind.Both => "обычные и автоматические",
                _ => "обычные",
            };
            parts.Add(
                $"Субтитры — {kind} ({order.SubLangs}), {order.SubFormat.ToUpperInvariant()}");
        }

        if (order.Items.HasFlag(OrderItems.Thumb))
        {
            var format = order.ThumbFormat is { } thumbFormat
                ? thumbFormat.ToUpperInvariant()
                : "как есть";
            parts.Add($"Превью — {format}");
        }

        // Куки — опция всего заказа (не предмета): перечисляется последней.
        if (order.CookiesBrowser is { } cookiesBrowser)
        {
            parts.Add(
                $"Куки — {cookiesBrowser[..1].ToUpperInvariant()}{cookiesBrowser[1..]}");
        }

        return "Опции заказа: " + string.Join("; ", parts);
    }

    /// <summary>Сокращает название для строки отчёта (длинные не растягивают лог).</summary>
    internal static string ShortenTitle(string title) =>
        title.Length <= ReportTitleMaxLength
            ? title
            : title[..(ReportTitleMaxLength - 1)] + "…";

    /// <summary>
    /// Разбирает строки flat-вывода в элементы. Строка — поля через
    /// <see cref="FlatDelimiter"/>: первые два фиксированы (индекс, id),
    /// последние три — длительность, название плейлиста, число элементов;
    /// название — всё между ними (склейка средних полей, если разделитель
    /// встретился в названии). Служебные строки (WARNING и т.п.) без
    /// разделителя отбрасываются. Непарсящийся индекс заменяется
    /// порядковым номером строки.
    /// </summary>
    /// <param name="lines">Все строки stdout+stderr анализа.</param>
    /// <param name="playlistTitle">Название плейлиста из первой строки (null — нет).</param>
    internal static List<PlaylistItem> ParseFlatLines(
        List<string> lines,
        out string? playlistTitle)
    {
        var items = new List<PlaylistItem>();
        playlistTitle = null;
        var fallbackIndex = 1;

        foreach (var line in lines)
        {
            var parts = line.Split(FlatDelimiter);
            if (parts.Length < 5)
            {
                continue;
            }

            var id = parts[1].Trim();
            if (id.Length == 0)
            {
                continue;
            }

            var index = int.TryParse(parts[0].Trim(), out var parsed) ? parsed : fallbackIndex;
            var title = string.Join(FlatDelimiter, parts[2..^3]).Trim();
            var duration = parts[^3].Trim();

            // Название плейлиста — второе поле с конца (последние три:
            // длительность ^3, название плейлиста ^2, число элементов ^1).
            var rawTitle = parts[^2].Trim();
            if (playlistTitle is null && rawTitle.Length > 0 && rawTitle != "NA")
            {
                playlistTitle = rawTitle;
            }

            items.Add(new PlaylistItem(
                index,
                id,
                title.Length > 0 ? title : id,
                duration.Length > 0 && duration != "NA" ? duration : null));

            fallbackIndex++;
        }

        return items;
    }

    /// <summary>
    /// Список доступных субтитров ссылки (<c>--list-subs --skip-download</c>)
    /// с фильтром по выбранному типу. Вывод не стримится в GUI — собирается
    /// в список и разбирается <see cref="SubsListParser"/>. Ошибки —
    /// исключением (пустой список — это «субтитров нет», не ошибка).
    /// </summary>
    /// <param name="url">Ссылка на видео.</param>
    /// <param name="kind">Тип субтитров: обычные, автоматические или оба.</param>
    /// <param name="cancellationToken">Отмена.</param>
    public async Task<IReadOnlyList<SubsLangInfo>> ListSubsAsync(
        string url,
        SubsKind kind,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new ArgumentException("Ссылка пуста.", nameof(url));
        }

        var location = YtDlpLocator.Locate()
            ?? throw new YtDmException(
                "yt-dlp не найден. Ожидаемые места: каталог инструментов приложения " +
                $"({AppPaths.ToolsDirectory}) или tools\\ репозитория. Установите инструменты.");

        // stdout и stderr читаются параллельно — добавляем под замком.
        var lines = new List<string>();
        var gate = new object();

        var exitCode = await YtDlpRunner.RunAsync(
            location.ExePath,
            ["--list-subs", "--skip-download", url],
            line => { lock (gate) { lines.Add(line); } },
            location.ToolsDirectory,
            cancellationToken);

        if (exitCode != 0)
        {
            throw new YtDmException(
                $"Не удалось получить список субтитров (код выхода yt-dlp {exitCode}).");
        }

        lock (gate)
        {
            return SubsListParser.Parse(lines, kind);
        }
    }

    /// <summary>Открывает папку загрузок в файловом менеджере (пункт 13 старого меню).</summary>
    public void OpenDownloadsFolder()
    {
        Directory.CreateDirectory(DownloadsDirectory);

        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo(DownloadsDirectory) { UseShellExecute = true });
        }
        else
        {
            Process.Start("xdg-open", DownloadsDirectory);
        }
    }
}