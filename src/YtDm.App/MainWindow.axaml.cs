using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Velopack;
using Velopack.Sources;
using YtDm.Core;

namespace YtDm.App;

/// <summary>
/// Главное окно: ссылка сверху + режим «Видео»/«Плейлист» + «заказ» из
/// галочек артефактов (видео / аудио / субтитры / превью). Галочка
/// раскрывает свой раздел настроек (выкл — раздел скрыт, не
/// полупрозрачный); заказ применяется к ссылке, сервис гоняет по одному
/// процессу yt-dlp на предмет × ссылку. Ничего не выбрано — кнопка
/// «Скачать» заблокирована. В разделе субтитров — кнопка «Найти
/// доступные» (компактный список языков, клик добавляет в строку);
/// в режиме «Плейлист» она ищет субтитры у первого видео плейлиста
/// («Найти у первого видео»). Режим «Плейлист» (0.2.0): ссылка
/// валидируется по форме (чистая ссылка «не того» режима — ошибка),
/// плейлист качается по элементам в playlists\&lt;имя&gt; с паузами и
/// статусом «видео i/N»; в конце прогона — итоговый отчёт (опции заказа +
/// каждый прогон «элемент × артефакт» со статусом ✅/❌).
/// Режим «Плейлист» (0.2.1): «Предзагрузить список»
/// загружает список элементов — выезжающий справа ящик с чек-листом
/// (диапазоны «1-10,15,20-30»), «Скачать выбранное» качает только
/// отмеченные; пока ящик открыт, основная «Скачать» выключена.
/// Опции загружаются между запусками, если в
/// настройках включено «Запоминать опции загрузки» (по умолчанию выкл —
/// окно свежее); режим, раскладка и пауза плейлиста запоминаются всегда.
/// </summary>
public partial class MainWindow : Window
{
    // Значения комбобоксов: индекс 0 = «как есть»/«максимум», дальше — по порядку.
    private static readonly int?[] QualityHeights = [null, 2160, 1440, 1080, 720, 480, 360];
    private static readonly string[] Containers = ["mp4", "mkv", "webm"];
    private static readonly string[] AudioFormats = ["mp3", "m4a", "wav", "flac", "opus"];
    private static readonly string[] ThumbFormats = ["jpg", "png", "webp"];
    private static readonly string[] SubFormats = ["srt", "vtt", "ttml", "best"];

    /// <summary>Значения комбобокса «Браузер» для <c>--cookies-from-browser</c>
    /// (строчными, как их принимает yt-dlp; порядок совпадает с элементами
    /// XAML; 0 — Firefox: по умолчанию, т.к. на Windows новые Chrome/Edge
    /// могут не читать куки — app-bound encryption).</summary>
    private static readonly string[] CookiesBrowsers =
        ["firefox", "edge", "chrome", "chromium", "brave", "opera", "vivaldi", "whale", "safari"];

    private const int MaxOutputLines = 2000;
    private const int TrimmedOutputLines = 1000;

    // Лента автообновлений — GitHub Releases репозитория (публикует
    // .github/workflows/release.yml по тегу v*). Та же ссылка — цель кнопки
    // «Репозиторий» в окне настроек.
    internal const string RepositoryUrl = "https://github.com/egor4ik04/YtDm";

    private AppSettings _settings;
    private DownloadService _service;
    private CancellationTokenSource? _cts;
    private int _outputLineCount;

    // Настройки плейлиста: _initializing — идёт инициализация (Checked из
    // XAML не должен перезаписывать настройки); _applyingSettings —
    // ApplyPlaylistSettings применяет настройки (обработчики изменений
    // не должны запускать сохранение).
    private bool _initializing = true;
    private bool _applyingSettings;

    // Поиск доступных субтитров: свой CTS (кнопка «Найти доступные») и
    // флаг перепрополнения списка (клик по уже выбранному языку должен
    // работать — сбрасываем SelectedIndex под защитой флага).
    private CancellationTokenSource? _subsCts;
    private bool _subsListUpdating;

    // Ящик выбора элементов плейлиста (0.2.1): проанализированный плейлист,
    // чек-лист элементов, состояние ящика, флаг идущего предзагрузки и ссылка,
    // для которой загружен список (при повторном открытии ящика без смены
    // ссылки выбор сохраняется, повторный анализ не нужен).
    private PlaylistInfo? _playlistInfo;
    private IReadOnlyList<PlaylistItemEntry>? _entries;
    private string? _playlistSourceUrl;
    private bool _drawerOpen;
    private bool _prefetching;

    // Слайд-анимация: твины поtransform'ам (новый твин того же трансформа
    // отменяет предыдущий).
    private readonly Dictionary<TranslateTransform, SlideTween> _slides = new();

    // Трансформы слайд-анимации (0.2.1): генератор имён XAML не создаёт
    // поля для не-контролов, поэтому забираем их из RenderTransform
    // сразу после InitializeComponent (в конструкторе). Слайд — только у
    // раздела плейлиста и ящика выбора; видимость VideoSection задаёт
    // галочка «Видео», без анимации.
    private readonly TranslateTransform PlaylistSectionTransform;
    private readonly TranslateTransform DrawerTransform;

    // Менеджер автообновлений (Velopack); проверка — только у установленной
    // копии (Setup.exe/AppImage), при отладке из bin IsInstalled == false.
    private UpdateManager? _updates;
    private bool _startupDone;

    /// <summary>Версия приложения из AssemblyInfo (в CI = имя тега без v).</summary>
    private static string AppVersion =>
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "?";

    public MainWindow()
    {
        _settings = SettingsStore.Load();
        _service = new DownloadService(_settings);

        InitializeComponent();

        // Трансформы слайдов — из RenderTransform (генератор имён их не
        // покрывает; см. поля выше). В XAML у бордеров трансформ задан —
        // null здесь невозможен.
        PlaylistSectionTransform = (TranslateTransform)PlaylistSection.RenderTransform!;
        DrawerTransform = (TranslateTransform)SelectionDrawer.RenderTransform!;

        // XAML мог дёрнуть Checked на радиокнопках — после этой точки
        // обработчики работают в обычном режиме.
        _initializing = false;

        // Версия в заголовке — чтобы обновление было видно без «О программе»
        // (CI проставляет версию из имени тега через -p:Version).
        Title = $"YtDm {AppVersion}";

        // Языки субтитров, «В папку с видео» и настройки плейлиста (режим,
        // раскладка, паузы) — всегда из настроек (это настройки, не состояние
        // заказа). Остальное — свежее или последний заказ, по тумблеру.
        SubsLangBox.Text = _settings.SubLangs;
        SubsInVideoCheck.IsChecked = _settings.SubsInVideoFolder;
        ApplyPlaylistSettings();
        if (_settings.RememberDownloadOptions)
        {
            ApplyRememberedOrder();
        }
        else
        {
            ResetOrderToDefaults();
        }
        UpdateSections();
        UpdateStartEnabled();
        UpdateFindSubsEnabled();
        UpdatePrefetchEnabled();

        _updates = new UpdateManager(new GithubSource(RepositoryUrl, accessToken: null, prerelease: false));
        Loaded += OnLoadedStartup;
    }

    // ---- Заказ: галочки и разделы ----

    /// <summary>Отмеченные галочки → набор предметов заказа.</summary>
    private OrderItems SelectedItems()
    {
        var items = OrderItems.None;
        if (VideoCheck.IsChecked == true) items |= OrderItems.Video;
        if (AudioCheck.IsChecked == true) items |= OrderItems.Audio;
        if (SubsCheck.IsChecked == true) items |= OrderItems.Subs;
        if (ThumbCheck.IsChecked == true) items |= OrderItems.Thumb;
        return items;
    }

    private void OnOrderChanged(object? sender, RoutedEventArgs e)
    {
        UpdateSections();
        UpdateStartEnabled();
    }

    /// <summary>Галочка «Куки из браузера»: комбобокс браузера активен
    /// только при включённой галочке (опция — явное согласие).</summary>
    private void OnCookiesChanged(object? sender, RoutedEventArgs e)
        => CookiesBox.IsEnabled = CookiesCheck.IsChecked == true;

    /// <summary>Галочка вкл → раздел раскрыт; выкл → раздел скрыт (не неактивный).</summary>
    private void UpdateSections()
    {
        VideoSection.IsVisible = VideoCheck.IsChecked == true;
        AudioSection.IsVisible = AudioCheck.IsChecked == true;
        SubsSection.IsVisible = SubsCheck.IsChecked == true;
        ThumbSection.IsVisible = ThumbCheck.IsChecked == true;
        UpdateSubsInVideoEnabled();
    }

    /// <summary>«В папку с видео» имеет смысл только при выбранном видео:
    /// без видео папки с видео нет, субтитры всегда идут в subs\.</summary>
    private void UpdateSubsInVideoEnabled()
        => SubsInVideoCheck.IsEnabled = VideoCheck.IsChecked == true;

    /// <summary>Ничего не выбрано → «Скачать» заблокирована; пока открыт
    /// ящик выбора или идёт предзагрузка списка — скачивание запускается
    /// только из ящика («Скачать выбранное»). Во время загрузки (_cts !=
    /// null) кнопка выключена — SetRunning(true) гасит её, а этот метод
    /// не должен включать обратно (его зовут и из CloseSelectionDrawer).</summary>
    private void UpdateStartEnabled()
        => StartButton.IsEnabled =
            SelectedItems() != OrderItems.None && _cts is null &&
            !_drawerOpen && !_prefetching;

    private void OnUrlTextChanged(object? sender, TextChangedEventArgs e)
    {
        UpdateModeHint();
        UpdateFindSubsEnabled();
        UpdatePrefetchEnabled();

        // Смена ссылки делает выбор недействительным: закрываем ящик и сбрасываем.
        if (_drawerOpen)
        {
            CloseSelectionDrawer();
        }
        _playlistInfo = null;
        _entries = null;
        _playlistSourceUrl = null;
    }

    /// <summary>«Найти доступные»: пуста ссылка или идёт загрузка — неактивна.</summary>
    private void UpdateFindSubsEnabled()
        => FindSubsButton.IsEnabled =
            _cts is null && (UrlBox.Text?.Trim() ?? "").Length > 0;

    // ---- Режим (Видео/Плейлист) и настройки плейлиста ----

    /// <summary>
    /// Переключение режима: показать/скрыть раздел плейлиста и статус,
    /// «Найти доступные» ↔ «Найти у первого видео», подсказка смешанной
    /// ссылки, сохранить режим в настройки. При инициализации (Checked из
    /// XAML) и при ApplyPlaylistSettings — молча: иначе установка значений
    /// запускала бы лишнее сохранение.
    /// </summary>
    private void OnModeChanged(object? sender, RoutedEventArgs e)
    {
        if (_initializing || _applyingSettings)
        {
            return;
        }

        SavePlaylistSettings();

        // При переключении группы срабатывают два события: новая кнопка
        // проверяется (состояние второй ещё устарело), затем старая
        // снимается. Направление определяем по кнопке-отправителю: если
        // она Checked — цель её режим, если Unchecked — режим другой.
        var targetPlaylist = ReferenceEquals(sender, PlaylistModeRadio)
            ? PlaylistModeRadio.IsChecked == true
            : VideoModeRadio.IsChecked != true;

        // Выбор элементов привязан к ссылке плейлиста: при смене режима
        // ящик закрывается.
        if (_drawerOpen)
        {
            CloseSelectionDrawer();
        }

        UpdateModeUi(animate: true, targetPlaylist);
        UpdateModeHint();
        UpdatePrefetchEnabled();
    }

    /// <summary>Галочка раскладки плейлиста: сохранить настройки.</summary>
    private void OnPlaylistLayoutChanged(object? sender, RoutedEventArgs e)
    {
        if (_initializing || _applyingSettings)
        {
            return;
        }

        SavePlaylistSettings();
    }

    /// <summary>Пауза между видео (мин/макс): сохранить настройки.</summary>
    private void OnPauseChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (_initializing || _applyingSettings)
        {
            return;
        }

        SavePlaylistSettings();
    }

    /// <summary>Показ/скрытие UI плейлиста в зависимости от режима.
    /// <paramref name="animate"/> — скольжение раздела плейлиста (включается
    /// справа / выезжает вправо); при инициализации и применении настроек —
    /// без анимации, сразу. <paramref name="targetPlaylist"/> — направление
    /// явно (при переключении группы первое событие приходит с устаревшим
    /// состоянием второй кнопки); без него — из состояния кнопок.</summary>
    private void UpdateModeUi(bool animate = false, bool? targetPlaylist = null)
    {
        var playlist = targetPlaylist ?? PlaylistModeRadio.IsChecked == true;
        if (animate)
        {
            AnimateModeSection(playlist);
        }
        else
        {
            // Инициализация/применение настроек: гасим возможный идущий
            // слайд и ставим раздел сразу — без анимации, высота карусели
            // снова авто.
            if (_slides.Remove(PlaylistSectionTransform, out var interrupted))
            {
                interrupted.Cancel();
            }
            PlaylistSection.IsVisible = playlist;
            PlaylistSectionTransform.X = 0;
            ModeSectionsGrid.Height = double.NaN;
        }

        PlaylistStatusText.IsVisible = playlist;
        UrlBox.PlaceholderText = playlist
            ? "Вставь ссылку на плейлист"
            : "Вставь ссылку на видео";
        if (!playlist)
        {
            PlaylistStatusText.Text = "";
        }

        FindSubsButton.Content = playlist
            ? "Найти у первого видео"
            : "Найти доступные";
    }

    /// <summary>Слайд-анимация раздела плейлиста при смене режима: карточка
    /// заезжает справа / выезжает вправо, а карусель (ModeSectionsGrid)
    /// одновременно раскрывается/сворачивается по высоте — контент под
    /// разделом не прыгает. Карусель с ClipToBounds: выезжающая карточка
    /// не рисует поверх соседних разделов. Новый твин того же трансформа
    /// отменяет предыдущий — при быстром переключении режимов анимации не
    /// наслаиваются; прерванный слайд продолжается с текущих позиций.</summary>
    private void AnimateModeSection(bool toPlaylist)
    {
        // Ширина выезда — из фактической laid-out ширины области разделов
        // (карточка плейлиста тянется на всю ширину), а не из ширины скрытой
        // карточки или константы: иначе первый слайд начинался из середины
        // окна. Запас +16 — чтобы карточка гарантированно ушла за правый край.
        var width = ModeSectionsGrid.Bounds.Width;
        if (width <= 0)
        {
            width = PlaylistSection.Bounds.Width;
        }
        if (width <= 0)
        {
            width = Bounds.Width; // окно ещё не разложено — разумный запас
        }
        var off = width + 16;

        // Идёт ли слайд этого раздела сейчас: да — продолжаем с текущих
        // позиций X и высоты (плавный разворот), нет — стартуем с чистого
        // состояния (карточка справа, карусель свёрнута).
        var midFlight = _slides.ContainsKey(PlaylistSectionTransform);

        if (toPlaylist)
        {
            PlaylistSection.IsVisible = true;

            // Естественная высота карточки — прямым измерением: layout ещё
            // не прошёл (карусель только что свёрнута), Bounds.Height == 0.
            PlaylistSection.Measure(new Avalonia.Size(width, double.PositiveInfinity));
            var h = PlaylistSection.DesiredSize.Height;
            if (h <= 0)
            {
                h = ModeSectionsGrid.Bounds.Height; // крайний случай — laid-out высота
            }

            if (!midFlight)
            {
                PlaylistSectionTransform.X = off;
                ModeSectionsGrid.Height = 0;
            }

            // По завершении высота снова авто — чтобы будущие изменения
            // контента перекладывали раздел естественным образом.
            AnimateModeSlide(0, h, () => ModeSectionsGrid.Height = double.NaN);
        }
        else
        {
            AnimateModeSlide(off, 0, () =>
            {
                PlaylistSection.IsVisible = false;
                PlaylistSectionTransform.X = 0;
                ModeSectionsGrid.Height = double.NaN; // снова авто
            });
        }
    }

    /// <summary>Твин слайда режима: X трансформа раздела плейлиста и высота
    /// карусели анимируются одновременно (ease-out cubic, ~220 мс).</summary>
    private void AnimateModeSlide(double toX, double toH, Action? onDone = null)
    {
        if (_slides.Remove(PlaylistSectionTransform, out var previous))
        {
            previous.Cancel();
        }

        // Текущая высота карусели: закреплённая — она и есть текущая
        // (слайд мог быть прерван на середине), авто — laid-out.
        var fromH = double.IsNaN(ModeSectionsGrid.Height)
            ? ModeSectionsGrid.Bounds.Height
            : ModeSectionsGrid.Height;
        var tween = new SlideTween(PlaylistSectionTransform, toX, () =>
        {
            _slides.Remove(PlaylistSectionTransform, out _);
            onDone?.Invoke();
        }, ModeSectionsGrid, fromH, toH);
        _slides[PlaylistSectionTransform] = tween;
    }

    /// <summary>Слайд-твин ящика выбора элементов: анимируется только X
    /// (ящик — оверлей, его высота не меняется). Новый твин того же
    /// трансформа отменяет предыдущий — двух анимаций одновременно не
    /// бывает.</summary>
    private void AnimateSlide(TranslateTransform transform, double to, Action? onDone = null)
    {
        if (_slides.Remove(transform, out var previous))
        {
            previous.Cancel();
        }

        var tween = new SlideTween(transform, to, () =>
        {
            _slides.Remove(transform, out _);
            onDone?.Invoke();
        }, null, 0, 0);
        _slides[transform] = tween;
    }

    /// <summary>Один слайд-твин (см. <see cref="AnimateSlide"/> и
    /// <see cref="AnimateModeSlide"/>): идёт по DispatcherTimer (UI-поток),
    /// ease-out cubic ~220 мс; по завершении вызывает onDone. Если задан
    /// heightTarget — одновременно анимирует его высоту (карусель режимов);
    /// у ящика выбора heightTarget == null.</summary>
    private sealed class SlideTween
    {
        private const int DurationMs = 220;

        private readonly TranslateTransform _transform;
        private readonly Action? _onDone;
        private readonly DispatcherTimer _timer;
        private readonly DateTime _start = DateTime.UtcNow;
        private readonly double _fromX;
        private readonly double _toX;
        private readonly Control? _heightTarget;
        private readonly double _fromH;
        private readonly double _toH;

        public SlideTween(TranslateTransform transform, double toX, Action? onDone,
            Control? heightTarget, double fromH, double toH)
        {
            _transform = transform;
            _onDone = onDone;
            _fromX = transform.X;
            _toX = toX;
            _heightTarget = heightTarget;
            _fromH = fromH;
            _toH = toH;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _timer.Tick += OnTick;
            _timer.Start();
        }

        private void OnTick(object? sender, EventArgs e)
        {
            var progress =
                Math.Min(1.0, (DateTime.UtcNow - _start).TotalMilliseconds / DurationMs);
            var eased = 1 - Math.Pow(1 - progress, 3); // ease-out cubic
            _transform.X = _fromX + (_toX - _fromX) * eased;
            if (_heightTarget != null)
            {
                _heightTarget.Height = _fromH + (_toH - _fromH) * eased;
            }

            if (progress >= 1.0)
            {
                _timer.Stop();
                _transform.X = _toX;
                if (_heightTarget != null)
                {
                    _heightTarget.Height = _toH;
                }
                _onDone?.Invoke();
            }
        }

        public void Cancel() => _timer.Stop();
    }

    /// <summary>
    /// Подсказка смешанной ссылки (watch?v=X&amp;list=Y): в режиме «Видео»
    /// скачается только видео, в режиме «Плейлист» — весь плейлист.
    /// Некритичная, скачивание не блокирует.
    /// </summary>
    private void UpdateModeHint()
    {
        var url = UrlBox.Text?.Trim() ?? "";
        string? hint = null;
        if (url.Length > 0 && LinkClassifier.Classify(url) == LinkKind.Mixed)
        {
            hint = PlaylistModeRadio.IsChecked == true
                ? "Смешанная ссылка (видео + плейлист): в режиме «Плейлист» скачается весь плейлист."
                : "Смешанная ссылка (видео + плейлист): в режиме «Видео» скачается только это видео.";
        }

        ModeHintText.Text = hint ?? "";
        ModeHintText.IsVisible = hint is not null;
    }

    /// <summary>Применяет настройки плейлиста (режим, раскладка, паузы) к элементам.</summary>
    private void ApplyPlaylistSettings()
    {
        _applyingSettings = true;
        try
        {
            VideoModeRadio.IsChecked = !_settings.PlaylistMode;
            PlaylistModeRadio.IsChecked = _settings.PlaylistMode;
            PlaylistPerItemCheck.IsChecked = _settings.PlaylistPerItemFolders;
            PauseMinBox.Value = _settings.PlaylistPauseMin;
            PauseMaxBox.Value = _settings.PlaylistPauseMax;
        }
        finally
        {
            _applyingSettings = false;
        }

        UpdateModeUi();
        UpdateModeHint();
    }

    /// <summary>Сохраняет все настройки плейлиста (всегда, независимо от
    /// тумблера «Запоминать опции загрузки»).</summary>
    private void SavePlaylistSettings()
    {
        _settings.PlaylistMode = PlaylistModeRadio.IsChecked == true;
        _settings.PlaylistPerItemFolders = PlaylistPerItemCheck.IsChecked == true;
        _settings.PlaylistPauseMin = (int)Math.Min(600, Math.Max(0, PauseMinBox.Value ?? 0));
        _settings.PlaylistPauseMax = (int)Math.Min(600, Math.Max(0, PauseMaxBox.Value ?? 0));
        SettingsStore.Save(_settings);
    }

    // ---- Запуск ----

    private async void OnStartClick(object? sender, RoutedEventArgs e)
        => await RunDownloadAsync(null);

    /// <summary>
    /// Общий запуск загрузки: <paramref name="selection"/> — выбранные
    /// элементы плейлиста (из ящика выбора; null — весь плейлист). Собирает
    /// заказ, валидирует режим, гоняет сервис с колбэками, мараленными в
    /// UI-поток. Вызывается кнопкой «Скачать» и «Скачать выбранное».
    /// </summary>
    private async Task RunDownloadAsync(PlaylistSelection? selection)
    {
        DownloadOrder order;
        try
        {
            order = BuildOrder();
        }
        catch (YtDmException ex)
        {
            await ShowErrorAsync(ex.Message);
            return;
        }

        // Запоминаем заказ для следующего запуска (если тумблер включён);
        // языки субтитров сохраняем всегда.
        RememberOrder();

        _cts = new CancellationTokenSource();
        SetRunning(true);
        OutputBox.Text = "";
        _outputLineCount = 0;
        ProgressBar.Value = 0;

        // Пока идёт загрузка — ящик выбора закрывается (его контролы всё
        // равно заблокированы); юзер смотрит вывод.
        if (_drawerOpen)
        {
            CloseSelectionDrawer();
        }

        try
        {
            if (PlaylistModeRadio.IsChecked == true)
            {
                // Плейлист: по элементам, с паузами и статусом; selection —
                // только отмеченные элементы (null — весь плейлист).
                PlaylistStatusText.Text = "";
                var summary = await _service.RunPlaylistAsync(
                    order,
                    selection,
                    line => Dispatcher.UIThread.Post(() => AppendLine(line)),
                    status => Dispatcher.UIThread.Post(() => PlaylistStatusText.Text = status),
                    _cts.Token);

                var total = summary.Downloaded + summary.Skipped;
                AppendLine(summary.Skipped > 0
                    ? $"Готово: скачано {summary.Downloaded}/{total}, пропущено {summary.Skipped}."
                    : $"Готово: скачано {summary.Downloaded}/{total}.");

                // Итоговый отчёт прогона: опции заказа + каждый прогон
                // «элемент × артефакт» со статусом ✅/❌ — после сводки,
                // отделённый разделителями (ошибки не теряются в потоке
                // вывода yt-dlp).
                foreach (var line in summary.Report)
                {
                    AppendLine(line);
                }
            }
            else
            {
                var failed = await _service.RunAsync(
                    order,
                    line => Dispatcher.UIThread.Post(() => AppendLine(line)),
                    _cts.Token);

                AppendLine(failed == 0
                    ? "Готово: все загрузки завершились успешно."
                    : $"Готово с ошибками: прогонов с ошибкой — {failed}.");
            }
        }
        catch (OperationCanceledException)
        {
            AppendLine("--- Отменено пользователем ---");
        }
        catch (YtDmException ex)
        {
            await ShowErrorAsync(ex.Message);
        }
        catch (Exception ex)
        {
            await ShowErrorAsync("Ошибка: " + ex.Message);
        }
        finally
        {
            // CTS освобождаем до SetRunning: UpdatePrefetchEnabled смотрит
            // на _cts is null.
            _cts?.Dispose();
            _cts = null;
            SetRunning(false);
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => _cts?.Cancel();

    /// <summary>Собирает заказ из интерфейса: галочки + параметры разделов.</summary>
    private DownloadOrder BuildOrder()
    {
        var url = UrlBox.Text?.Trim() ?? "";
        if (url.Length == 0)
        {
            throw new YtDmException("Вставь ссылку.");
        }

        var items = SelectedItems();
        if (items == OrderItems.None)
        {
            throw new YtDmException("Отметь, что скачать (хотя бы один предмет).");
        }

        // Валидация режима: чистая ссылка «не того» режима — ошибка;
        // смешанная годится в оба режима, Unknown передаётся yt-dlp как есть.
        var playlistMode = PlaylistModeRadio.IsChecked == true;
        var mismatch = LinkClassifier.ModeMismatchError(
            LinkClassifier.Classify(url), playlistMode);
        if (mismatch is not null)
        {
            throw new YtDmException(mismatch);
        }

        return new DownloadOrder
        {
            Urls = [url],
            Items = items,
            MaxHeight = QualityHeights[QualityBox.SelectedIndex],
            Container = FromBox(ContainerBox, Containers),
            AudioFormat = FromBox(AudioBox, AudioFormats),
            ThumbFormat = FromBox(ThumbBox, ThumbFormats),
            SubLangs = SubLangs(),
            SubFormat = SubFormats[SubFormatBox.SelectedIndex],
            Subs = SelectedSubsKind(),
            SubsInVideoFolder = SubsInVideoCheck.IsChecked == true,
            // Куки из браузера (если галочка включена): комбобокс при этом
            // всегда выбран (дефолт 0 — Firefox); null — опция выключена.
            CookiesBrowser = CookiesCheck.IsChecked == true
                ? CookiesBrowsers[Math.Max(0, CookiesBox.SelectedIndex)]
                : null,
        };
    }

    /// <summary>Значение комбобокса; индекс 0 — «как есть» (null).</summary>
    private static string? FromBox(ComboBox box, string[] values) =>
        box.SelectedIndex == 0 ? null : values[box.SelectedIndex - 1];

    /// <summary>Тип субтитров из комбобокса (порядок совпадает с <see cref="SubsKind"/>).</summary>
    private SubsKind SelectedSubsKind() => (SubsKind)SubsKindBox.SelectedIndex;

    private string SubLangs() => SubsLangBox.Text?.Trim() ?? "";

    // ---- «Найти доступные» субтитры ----

    private async void OnFindSubsClick(object? sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text?.Trim() ?? "";
        if (url.Length == 0)
        {
            return; // кнопка при пустой ссылке неактивна — на всякий случай
        }

        var kind = SelectedSubsKind();
        FindSubsButton.IsEnabled = false;
        SubsWarnText.IsVisible = false;
        SubsListBox.IsVisible = false;

        _subsCts = new CancellationTokenSource();
        try
        {
            // В режиме плейлиста субтитры ищутся у первого видео плейлиста.
            var found = PlaylistModeRadio.IsChecked == true
                ? await ListSubsFromPlaylistAsync(url, kind, _subsCts.Token)
                : await _service.ListSubsAsync(url, kind, _subsCts.Token);
            ShowSubsList(found);
        }
        catch (OperationCanceledException)
        {
            // Отмена поиска — тихо.
        }
        catch (YtDmException ex)
        {
            SubsWarnText.Text = ex.Message;
            SubsWarnText.IsVisible = true;
        }
        finally
        {
            _subsCts?.Dispose();
            _subsCts = null;
            UpdateFindSubsEnabled();
        }
    }

    /// <summary>
    /// Субтитры в режиме плейлиста: анализ плейлиста (кэш в сервисе) и
    /// поиск у первых элементов — до пяти: первое видео может быть
    /// недоступно или без субтитров выбранного типа. Любой ответ (включая
    /// пустой список) завершает поиск; ошибка — переход к следующему
    /// элементу.
    /// </summary>
    private async Task<IReadOnlyList<SubsLangInfo>> ListSubsFromPlaylistAsync(
        string url, SubsKind kind, CancellationToken token)
    {
        var playlist = await _service.AnalyzePlaylistAsync(url, token);

        // Не-YouTube плейлисты: ищем прямо по ссылке плейлиста — yt-dlp сам
        // возьмёт первое доступное видео.
        if (!LinkClassifier.IsYouTubeUrl(playlist.Url))
        {
            return await _service.ListSubsAsync(playlist.Url, kind, token);
        }

        YtDmException? lastError = null;
        var attempts = Math.Min(5, playlist.Items.Count);
        for (var i = 0; i < attempts; i++)
        {
            try
            {
                return await _service.ListSubsAsync(
                    $"https://www.youtube.com/watch?v={playlist.Items[i].VideoId}",
                    kind,
                    token);
            }
            catch (YtDmException ex)
            {
                lastError = ex;
            }
        }

        throw lastError ?? new YtDmException("Не удалось получить субтитры плейлиста.");
    }

    /// <summary>
    /// Показывает компактный список найденных языков и некритичное
    /// предупреждение: субтитров нет вовсе либо среди найденных нет ни
    /// одного языка из строки юзера.
    /// </summary>
    private void ShowSubsList(IReadOnlyList<SubsLangInfo> found)
    {
        _subsListUpdating = true;
        SubsListBox.ItemsSource = found
            .Select(f => new SubsLangItem(f.Code, f.Name))
            .ToList();
        SubsListBox.SelectedIndex = -1;
        _subsListUpdating = false;
        SubsListBox.IsVisible = found.Count > 0;

        if (found.Count == 0)
        {
            SubsWarnText.Text = "Субтитры выбранного типа для этой ссылки не найдены.";
            SubsWarnText.IsVisible = true;
            return;
        }

        var mine = SubLangs().Split(',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (mine.Length > 0 &&
            !mine.Any(code => found.Any(f => f.Code.Equals(code, StringComparison.OrdinalIgnoreCase))))
        {
            SubsWarnText.Text =
                $"Среди доступных нет твоих языков ({string.Join(", ", mine)}).";
            SubsWarnText.IsVisible = true;
        }
    }

    /// <summary>Клик по языку в списке добавляет его в строку «ru,en».</summary>
    private void OnSubsLangClick(object? sender, SelectionChangedEventArgs e)
    {
        if (_subsListUpdating || SubsListBox.SelectedItem is not SubsLangItem item)
        {
            return;
        }

        var langs = SubLangs().Split(',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (!langs.Contains(item.Code, StringComparer.OrdinalIgnoreCase))
        {
            langs.Add(item.Code);
            SubsLangBox.Text = string.Join(",", langs);
        }

        // Сбрасываем выделение, чтобы повторный клик по тому же языку сработал.
        _subsListUpdating = true;
        SubsListBox.SelectedIndex = -1;
        _subsListUpdating = false;
    }

    /// <summary>Элемент компактного списка субтитров: «код — имя».</summary>
    private sealed record SubsLangItem(string Code, string Name)
    {
        public override string ToString() => $"{Code} — {Name}";
    }

    // ---- Предзагрузка списка и ящик выбора элементов (0.2.1) ----

    /// <summary>«Предзагрузить список»: режим «Плейлист» + непустая ссылка
    /// + не идёт загрузка/предзагрузка списка.</summary>
    private void UpdatePrefetchEnabled()
        => PrefetchButton.IsEnabled =
            PlaylistModeRadio.IsChecked == true &&
            (UrlBox.Text?.Trim() ?? "").Length > 0 &&
            _cts is null &&
            !_prefetching;

    /// <summary>
    /// «Предзагрузить список»: анализ плейлиста (сервис кэширует по
    /// нормализованному URL), сборка чек-листа и открытие ящика. Если ссылка
    /// не менялась с прошлого анализа — список переиспользуется (выбор
    /// сохраняется). Пока идёт предзагрузка или открыт ящик, основная
    /// «Скачать» выключена — скачивание выбранного идёт кнопкой
    /// «Скачать выбранное» внутри ящика.
    /// </summary>
    private async void OnPrefetchClick(object? sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text?.Trim() ?? "";
        if (url.Length == 0 || _prefetching)
        {
            return;
        }

        _prefetching = true;
        PrefetchButton.Content = "Загрузка списка…";
        UpdatePrefetchEnabled();
        UpdateStartEnabled();

        try
        {
            PlaylistInfo info;
            var cached = _playlistInfo is not null && _entries is not null &&
                         string.Equals(_playlistSourceUrl, url,
                             StringComparison.OrdinalIgnoreCase);
            if (cached)
            {
                info = _playlistInfo!;
            }
            else
            {
                info = await _service.AnalyzePlaylistAsync(url);

                // Пока шёл анализ, могли сменить режим или ссылку: не
                // перетираем кэш и не открываем ящик для чужой ссылки.
                if (PlaylistModeRadio.IsChecked != true ||
                    (UrlBox.Text?.Trim() ?? "") != url)
                {
                    return;
                }

                _playlistInfo = info;
                _playlistSourceUrl = url;
                BuildEntries(info);
            }

            DrawerTitleText.Text = string.IsNullOrEmpty(info.Title)
                ? $"Элементы ({info.Items.Count})"
                : $"{info.Title} ({info.Items.Count})";
            OpenSelectionDrawer();
        }
        catch (YtDmException ex)
        {
            await ShowErrorAsync(ex.Message);
        }
        catch (Exception ex)
        {
            await ShowErrorAsync("Ошибка: " + ex.Message);
        }
        finally
        {
            _prefetching = false;
            PrefetchButton.Content = "Предзагрузить список";
            UpdatePrefetchEnabled();
            UpdateStartEnabled();
        }
    }

    /// <summary>Собирает записи чек-листа из проанализированного плейлиста:
    /// «NNN. Название (длительность)», разрядность индекса — по числу
    /// элементов (минимум 2); подписывается на галочки, чтобы счётчик
    /// выбора и «Скачать выбранное» реагировали на изменения.</summary>
    private void BuildEntries(PlaylistInfo info)
    {
        var width = Math.Max(2,
            info.Items.Count.ToString(CultureInfo.InvariantCulture).Length);
        var entries = new List<PlaylistItemEntry>(info.Items.Count);
        foreach (var item in info.Items)
        {
            var label = item.Index.ToString(new string('0', width),
                            CultureInfo.InvariantCulture) + ". " + item.Title;
            var duration = FormatDuration(item.Duration);
            if (duration is not null)
            {
                label += $" ({duration})";
            }

            var entry = new PlaylistItemEntry(item.Index, label);
            entry.PropertyChanged += OnEntryPropertyChanged;
            entries.Add(entry);
        }

        _entries = entries;
        ItemsList.ItemsSource = entries;
        RangeErrorText.IsVisible = false;
        RefreshSelectionUi();
    }

    /// <summary>Длительность: секунды строкой → m:ss / h:mm:ss; если уже
    /// содержит «:» — как есть; null/пусто/неразборимо — скобки опускаем.</summary>
    private static string? FormatDuration(string? duration)
    {
        if (string.IsNullOrWhiteSpace(duration))
        {
            return null;
        }

        if (duration.Contains(':'))
        {
            return duration;
        }

        if (!double.TryParse(duration, NumberStyles.None,
                CultureInfo.InvariantCulture, out var seconds) || seconds < 0)
        {
            return null;
        }

        var total = (int)seconds;
        var hours = total / 3600;
        var minutes = total % 3600 / 60;
        var secs = total % 60;
        return hours > 0
            ? $"{hours}:{minutes:D2}:{secs:D2}"
            : $"{minutes}:{secs:D2}";
    }

    /// <summary>Насколько ящик «убран» вправо при закрытии: ширина + правый
    /// отступ (до первого layout — 400 + 16 из XAML).</summary>
    private double DrawerOffX()
        => SelectionDrawer.Bounds.Width > 0
            ? SelectionDrawer.Bounds.Width + 16
            : 416.0;

    /// <summary>Открыть ящик: затемнение + въезд справа.</summary>
    private void OpenSelectionDrawer()
    {
        _drawerOpen = true;
        Scrim.IsVisible = true;
        SelectionDrawer.IsVisible = true;
        DrawerTransform.X = DrawerOffX();
        AnimateSlide(DrawerTransform, 0);
        UpdateStartEnabled();
    }

    /// <summary>Закрыть ящик: выезд вправо, затемнение убирается сразу.</summary>
    private void CloseSelectionDrawer()
    {
        _drawerOpen = false;
        Scrim.IsVisible = false;
        var off = DrawerOffX();
        AnimateSlide(DrawerTransform, off, () =>
        {
            SelectionDrawer.IsVisible = false;
            DrawerTransform.X = 0;
        });
        UpdateStartEnabled();
    }

    private void OnDrawerCloseClick(object? sender, RoutedEventArgs e)
        => CloseSelectionDrawer();

    /// <summary>Клик по затемнению — закрыть ящик.</summary>
    private void OnScrimPointerPressed(object? sender, PointerPressedEventArgs e)
        => CloseSelectionDrawer();

    /// <summary>Esc — закрыть ящик выбора, если он открыт.</summary>
    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _drawerOpen)
        {
            CloseSelectionDrawer();
            e.Handled = true;
        }
    }

    private void OnSelectAllClick(object? sender, RoutedEventArgs e)
        => SetAllSelected(true);

    private void OnClearSelectionClick(object? sender, RoutedEventArgs e)
        => SetAllSelected(false);

    private void SetAllSelected(bool selected)
    {
        if (_entries is null)
        {
            return;
        }

        foreach (var entry in _entries)
        {
            entry.IsSelected = selected;
        }

        RefreshSelectionUi();
    }

    /// <summary>Применить диапазон «1-10,15,20-30»: выбор замещается
    /// разобранной строкой целиком; ошибка разбора — под полем ввода.</summary>
    private void OnRangeApplyClick(object? sender, RoutedEventArgs e)
    {
        if (_entries is null)
        {
            return;
        }

        PlaylistSelection selection;
        try
        {
            selection = PlaylistSelection.Parse(
                RangeBox.Text?.Trim() ?? "", _entries.Count);
        }
        catch (YtDmException ex)
        {
            RangeErrorText.Text = ex.Message;
            RangeErrorText.IsVisible = true;
            return;
        }

        foreach (var entry in _entries)
        {
            entry.IsSelected = selection.Contains(entry.Index);
        }

        RangeErrorText.IsVisible = false;
        RefreshSelectionUi();
    }

    /// <summary>Изменение галочки чек-листа — обновить счётчик и кнопку
    /// «Скачать выбранное».</summary>
    private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlaylistItemEntry.IsSelected))
        {
            RefreshSelectionUi();
        }
    }

    private int SelectedCount() => _entries?.Count(entry => entry.IsSelected) ?? 0;

    /// <summary>Счётчик «Выбрано: K из N», подсказка при пустом выборе и
    /// активность «Скачать выбранное» (K &gt; 0 и загрузка не идёт).</summary>
    private void RefreshSelectionUi()
    {
        if (_entries is null)
        {
            return;
        }

        var count = SelectedCount();
        SelectionCountText.Text = $"Выбрано: {count} из {_entries.Count}";
        SelectionHintText.IsVisible = count == 0;
        DownloadSelectedButton.IsEnabled = count > 0 && _cts is null;
    }

    /// <summary>Скачать только выбранное: собрать номера из галочек и
    /// запустить общий запуск с selection.</summary>
    private async void OnDownloadSelectedClick(object? sender, RoutedEventArgs e)
    {
        var entries = _entries;
        if (entries is null)
        {
            return;
        }

        var indices = entries
            .Where(entry => entry.IsSelected)
            .Select(entry => entry.Index)
            .ToList();
        if (indices.Count == 0)
        {
            return; // кнопка при пустом выборе неактивна — на всякий случай
        }

        await RunDownloadAsync(PlaylistSelection.FromIndices(indices));
    }

    // ---- Запоминание заказа (тумблер «Запоминать опции загрузки») ----

    /// <summary>Восстанавливает последний заказ из настроек (галочки + индексы).</summary>
    private void ApplyRememberedOrder()
    {
        var items = (OrderItems)_settings.LastOrderItems;
        VideoCheck.IsChecked = items.HasFlag(OrderItems.Video);
        AudioCheck.IsChecked = items.HasFlag(OrderItems.Audio);
        SubsCheck.IsChecked = items.HasFlag(OrderItems.Subs);
        ThumbCheck.IsChecked = items.HasFlag(OrderItems.Thumb);

        QualityBox.SelectedIndex = ClampIndex(QualityBox, _settings.LastQualityIndex);
        ContainerBox.SelectedIndex = ClampIndex(ContainerBox, _settings.LastContainerIndex);
        AudioBox.SelectedIndex = ClampIndex(AudioBox, _settings.LastAudioIndex);
        ThumbBox.SelectedIndex = ClampIndex(ThumbBox, _settings.LastThumbIndex);
        SubsKindBox.SelectedIndex = ClampIndex(SubsKindBox, _settings.LastSubsKindIndex);
        SubFormatBox.SelectedIndex = ClampIndex(SubFormatBox, _settings.LastSubFormatIndex);

        // Куки: галочка (при IsChecked сработает OnCookiesChanged —
        // комбобокс включится/выключится сам).
        CookiesCheck.IsChecked = _settings.LastCookiesEnabled;
        CookiesBox.SelectedIndex = ClampIndex(CookiesBox, _settings.LastCookiesBrowserIndex);
    }

    /// <summary>Свежее окно: все галочки сняты, значения — дефолты из XAML.</summary>
    private void ResetOrderToDefaults()
    {
        VideoCheck.IsChecked = false;
        AudioCheck.IsChecked = false;
        SubsCheck.IsChecked = false;
        ThumbCheck.IsChecked = false;

        QualityBox.SelectedIndex = 0;
        ContainerBox.SelectedIndex = 0;
        AudioBox.SelectedIndex = 0;
        ThumbBox.SelectedIndex = 0;
        SubsKindBox.SelectedIndex = 0;
        SubFormatBox.SelectedIndex = 3; // Best

        CookiesCheck.IsChecked = false;
        CookiesBox.SelectedIndex = 0;
        CookiesBox.IsEnabled = false;
    }

    /// <summary>
    /// Сохраняет заказ (если тумблер включён); языки субтитров и
    /// «В папку с видео» сохраняются всегда (это настройки) — при нажатии
    /// «Скачать».
    /// </summary>
    private void RememberOrder()
    {
        var langs = SubLangs();
        _settings.SubLangs = langs.Length > 0 ? langs : "ru,en";
        _settings.SubsInVideoFolder = SubsInVideoCheck.IsChecked == true;

        if (_settings.RememberDownloadOptions)
        {
            _settings.LastOrderItems = (int)SelectedItems();
            _settings.LastQualityIndex = QualityBox.SelectedIndex;
            _settings.LastContainerIndex = ContainerBox.SelectedIndex;
            _settings.LastAudioIndex = AudioBox.SelectedIndex;
            _settings.LastThumbIndex = ThumbBox.SelectedIndex;
            _settings.LastSubsKindIndex = SubsKindBox.SelectedIndex;
            _settings.LastSubFormatIndex = SubFormatBox.SelectedIndex;
            _settings.LastCookiesEnabled = CookiesCheck.IsChecked == true;
            _settings.LastCookiesBrowserIndex = CookiesBox.SelectedIndex;
        }

        SettingsStore.Save(_settings);
    }

    private static int ClampIndex(ComboBox box, int index) =>
        Math.Clamp(index, 0, Math.Max(0, box.Items.Count - 1));

    // ---- Вывод и прогресс ----

    private void AppendLine(string line)
    {
        OutputBox.Text += line + Environment.NewLine;

        // Обрезаем историю, чтобы вывод не разрастался бесконечно.
        if (++_outputLineCount >= MaxOutputLines)
        {
            var lines = OutputBox.Text.Split('\n');
            if (lines.Length > TrimmedOutputLines)
            {
                OutputBox.Text = string.Join('\n', lines[^TrimmedOutputLines..]) + "\n";
                _outputLineCount = TrimmedOutputLines;
            }
        }

        if (YtDlpProgress.TryParsePercent(line, out var percent))
        {
            ProgressBar.Value = Math.Clamp(percent, 0, 100);
        }
    }

    // Держим вывод прокрученным вниз при обновлении.
    private void OnOutputTextChanged(object? sender, TextChangedEventArgs e)
        => OutputBox.CaretIndex = OutputBox.Text?.Length ?? 0;

    private void SetRunning(bool running)
    {
        if (running)
        {
            StartButton.IsEnabled = false;
        }
        else
        {
            UpdateStartEnabled();
        }

        // Кнопка предзагрузки: пока идёт загрузка, _cts != null — выключена;
        // после — включается обратно по режиму и ссылке.
        UpdatePrefetchEnabled();

        CancelButton.IsEnabled = running;
        VideoCheck.IsEnabled = !running;
        AudioCheck.IsEnabled = !running;
        SubsCheck.IsEnabled = !running;
        SubsInVideoCheck.IsEnabled = !running && VideoCheck.IsChecked == true;
        ThumbCheck.IsEnabled = !running;
        CookiesCheck.IsEnabled = !running;
        CookiesBox.IsEnabled = !running && CookiesCheck.IsChecked == true;
        PlaylistPerItemCheck.IsEnabled = !running;
        PauseMinBox.IsEnabled = !running;
        PauseMaxBox.IsEnabled = !running;
        FindSubsButton.IsEnabled = !running && (UrlBox.Text?.Trim() ?? "").Length > 0;
        OpenFolderButton.IsEnabled = !running;
        SettingsButton.IsEnabled = !running;

        // Ящик выбора (0.2.1): пока идёт загрузка, чек-лист и диапазоны
        // заблокированы; после — «Скачать выбранное» восстанавливается по
        // числу отмеченных (K > 0).
        SelectAllButton.IsEnabled = !running;
        ClearSelectionButton.IsEnabled = !running;
        ItemsList.IsEnabled = !running;
        RangeBox.IsEnabled = !running;
        RangeApplyButton.IsEnabled = !running;
        DownloadSelectedButton.IsEnabled = !running && SelectedCount() > 0;
    }

    // ---- Прочее ----

    private void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            _service.OpenDownloadsFolder();
        }
        catch (Exception ex)
        {
            _ = ShowErrorAsync("Не удалось открыть папку: " + ex.Message);
        }
    }

    private async void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(_settings, _updates);
        var saved = await dialog.ShowDialog<bool?>(this);
        if (saved == true)
        {
            // Перечитываем настройки; языки субтитров — всегда из настроек.
            // Заказ подставляем, если тумблер запоминания включён (юзер мог
            // включить его только что); выключен — текущая форма не трогаем.
            _settings = SettingsStore.Load();
            _service = new DownloadService(_settings);
            SubsLangBox.Text = _settings.SubLangs;
            SubsInVideoCheck.IsChecked = _settings.SubsInVideoFolder;
            ApplyPlaylistSettings();
            if (_settings.RememberDownloadOptions)
            {
                ApplyRememberedOrder();
            }
            UpdateSections();
            UpdateStartEnabled();
            UpdateFindSubsEnabled();
        }
    }

    // ---- Запуск: автообновления + bootstrap инструментов ----

    /// <summary>
    /// Последовательность запуска: сначала проверка обновлений (только у
    /// установленной через Velopack копии и если тумблер включён), затем
    /// проверка инструментов — если не найдено, открывается диалог
    /// «Инструменты не найдены» со скачиванием. В конце — тихое автообновление
    /// yt-dlp (не чаще раза в день), в фоне, окно не блокирует.
    /// </summary>
    private async void OnLoadedStartup(object? sender, EventArgs e)
    {
        if (_startupDone)
        {
            return;
        }
        _startupDone = true;

        // 1. Автообновления — только если приложение установлено через Velopack
        //    и юзер не выключил автопроверку (ручная кнопка работает всегда).
        if (_updates != null && _updates.IsInstalled && _settings.AutoCheckUpdates)
        {
            await CheckUpdatesAsync();
        }

        // 2. Bootstrap инструментов — если локатор не нашёл ничего.
        await ShowToolsDialogIfMissingAsync();

        // 3. Тихое автообновление yt-dlp — в background, ошибки проглатываем.
        _ = TryAutoUpdateYtDlpAsync();
    }

    /// <summary>
    /// Тихое автообновление yt-dlp: не чаще раза в день, только если yt-dlp
    /// управляется приложением (локатор нашёл его в каталоге инструментов
    /// юзера) — чтобы не плодить копию поверх «своего» yt-dlp из PATH и не
    /// пересекаться с bootstrap-диалогом. Ошибки молча игнорируем: обновление
    /// — best effort (сети может не быть); результат виден в настройках.
    /// </summary>
    private async Task TryAutoUpdateYtDlpAsync()
    {
        try
        {
            if (!_settings.AutoUpdateYtDlp)
            {
                return;
            }
            if (_settings.LastYtDlpAutoUpdate is { } last && DateTime.Now - last < TimeSpan.FromDays(1))
            {
                return;
            }

            var location = YtDlpLocator.Locate();
            if (location?.ToolsDirectory is null ||
                !string.Equals(location.ToolsDirectory, AppPaths.ToolsDirectory, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            await ToolInstaller.InstallAsync("yt-dlp", _ => { }, CancellationToken.None);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _settings.LastYtDlpAutoUpdate = DateTime.Now;
                SettingsStore.Save(_settings);
            });
        }
        catch
        {
            // Намеренно пусто: автообновление yt-dlp — best effort.
        }
    }

    /// <summary>
    /// Проверка обновлений: если обновление уже скачано — диалог применения;
    /// иначе — поиск новой версии в ленте GitHub Releases. Ошибки молча
    /// игнорируем: приложение работает и без обновлений. Время проверки
    /// (даже неуспешной) сохраняем — видно в настройках.
    /// </summary>
    private async Task CheckUpdatesAsync()
    {
        try
        {
            _settings.LastUpdateCheck = DateTime.Now;
            SettingsStore.Save(_settings);

            // Обновление скачано, но не применено (приложение закрыли раньше)?
            if (_updates!.UpdatePendingRestart != null)
            {
                await ShowUpdateDialogAsync(null);
            }
            else
            {
                var update = await _updates.CheckForUpdatesAsync();
                if (update != null)
                {
                    await ShowUpdateDialogAsync(update);
                }
            }
        }
        catch
        {
            // Намеренно пусто: проверки обновлений — best effort (сети может не быть).
        }
    }

    /// <summary>
    /// Bootstrap инструментов: если <see cref="YtDlpLocator"/> не нашёл yt-dlp
    /// (ни в каталоге юзера, ни в репозитории, ни в PATH) — предлагаем скачать
    /// yt-dlp/ffmpeg/deno через <see cref="ToolsDialog"/>.
    /// </summary>
    private async Task ShowToolsDialogIfMissingAsync()
    {
        if (YtDlpLocator.Locate() is not null)
        {
            return;
        }

        await new ToolsDialog().ShowDialog<bool?>(this);
    }

    private async Task ShowUpdateDialogAsync(UpdateInfo? update)
        => await new UpdateDialog(_updates!, update).ShowDialog<bool?>(this);

    private async Task ShowErrorAsync(string message)
        => await new MessageDialog(message).ShowDialog<bool?>(this);
}