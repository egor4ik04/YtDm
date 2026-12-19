using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Velopack;
using Velopack.Sources;
using YtDm.Core;

namespace YtDm.App;

/// <summary>
/// Главное окно: выбор действия, параметры, запуск yt-dlp с живым выводом
/// и прогрессом. Пресеты повторяют YT_MENU.bat; меню сокращено по отзыву
/// пользователя (19.12.2026): пункты видео объединены, пакетный режим убран,
/// показ/скачивание субтитров консолидированы с выбором типа.
/// </summary>
public partial class MainWindow : Window
{
    // Значения комбобоксов: индекс 0 = «как есть»/«максимум», дальше — по порядку.
    private static readonly int?[] QualityHeights = [null, 2160, 1440, 1080, 720, 480, 360];
    private static readonly string[] Containers = ["mp4", "mkv", "webm"];
    private static readonly string[] AudioFormats = ["mp3", "m4a", "wav", "flac", "opus"];
    private static readonly string[] ThumbFormats = ["jpg", "png", "webp"];
    private static readonly string[] SubFormats = ["srt", "vtt", "ttml", "best"];

    // Пункты меню 1–8 (кнопка «открыть папку загрузок» — отдельная).
    private static readonly string[] MenuTitles =
    [
        "1) Скачать видео",
        "2) Только аудио",
        "3) Только превью",
        "4) Показать субтитры",
        "5) Скачать субтитры",
        "6) Видео + обычные субтитры",
        "7) Видео + автоматические субтитры",
        "8) Показать доступные форматы видео/аудио",
    ];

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

        // Версия в заголовке — чтобы обновление было видно без «О программе»
        // (CI проставляет версию из имени тега через -p:Version).
        Title = $"YtDm {AppVersion}";

        foreach (var title in MenuTitles)
        {
            ModeBox.Items.Add(title);
        }

        ModeBox.SelectedIndex = 0;
        SubsLangBox.Text = _settings.SubLangs;
        ApplyRememberedSelections();

        _updates = new UpdateManager(new GithubSource(RepositoryUrl, accessToken: null, prerelease: false));
        Loaded += OnLoadedStartup;
    }

    // ---- Выбор действия и видимость параметров ----

    private void OnModeChanged(object? sender, SelectionChangedEventArgs e) => UpdatePanels();

    private void UpdatePanels()
    {
        QualityRow.IsVisible = false;
        ContainerRow.IsVisible = false;
        AudioRow.IsVisible = false;
        ThumbRow.IsVisible = false;
        SubsKindRow.IsVisible = false;
        SubsLangRow.IsVisible = false;
        SubFormatRow.IsVisible = false;

        switch (ModeBox.SelectedIndex)
        {
            case 0: // 1) видео: качество + контейнер (дефолты — максимум и «как есть»)
                QualityRow.IsVisible = true;
                ContainerRow.IsVisible = true;
                break;
            case 1: // 2) аудио
                AudioRow.IsVisible = true;
                break;
            case 2: // 3) превью
                ThumbRow.IsVisible = true;
                break;
            case 3: // 4) показать субтитры: только тип (--list-subs перечисляет все)
                SubsKindRow.IsVisible = true;
                break;
            case 4: // 5) скачать субтитры: тип + языки + формат
                SubsKindRow.IsVisible = true;
                SubsLangRow.IsVisible = true;
                SubFormatRow.IsVisible = true;
                break;
            case 5: // 6) видео + обычные субтитры
            case 6: // 7) видео + авто-субтитры (тип задан пунктом)
                QualityRow.IsVisible = true;
                ContainerRow.IsVisible = true;
                SubsLangRow.IsVisible = true;
                SubFormatRow.IsVisible = true;
                break;
        }
    }

    // ---- Запуск ----

    private async void OnStartClick(object? sender, RoutedEventArgs e)
    {
        YtDlpOptions options;
        try
        {
            options = BuildOptions();
        }
        catch (YtDmException ex)
        {
            await ShowErrorAsync(ex.Message);
            return;
        }

        // Запоминаем выбранные параметры для следующего запуска (IDEAS #6).
        RememberSelections();

        _cts = new CancellationTokenSource();
        SetRunning(true);
        OutputBox.Text = "";
        _outputLineCount = 0;
        ProgressBar.Value = 0;

        try
        {
            var failed = await _service.RunAsync(
                options,
                line => Dispatcher.UIThread.Post(() => AppendLine(line)),
                _cts.Token);

            AppendLine(failed == 0
                ? "Готово: все загрузки завершились успешно."
                : $"Готово с ошибками: ссылок с ошибкой — {failed}.");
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
            SetRunning(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => _cts?.Cancel();

    /// <summary>Собирает параметры действия из интерфейса (пресеты — как в батнике).</summary>
    private YtDlpOptions BuildOptions()
    {
        var url = UrlBox.Text?.Trim() ?? "";
        if (url.Length == 0)
        {
            throw new YtDmException("Вставь ссылку.");
        }

        return ModeBox.SelectedIndex switch
        {
            0 => MakeVideo(url),
            1 => new YtDlpOptions
            {
                Mode = DownloadMode.Audio, Urls = [url], AudioFormat = FromBox(AudioBox, AudioFormats),
            },
            2 => new YtDlpOptions
            {
                Mode = DownloadMode.Thumb, Urls = [url], ThumbFormat = FromBox(ThumbBox, ThumbFormats),
            },
            3 => new YtDlpOptions { Mode = DownloadMode.ListSubs, Urls = [url], Subs = SelectedSubsKind() },
            4 => MakeSubs(url),
            5 => MakeVideoWithSubs(url, SubsKind.Regular),
            6 => MakeVideoWithSubs(url, SubsKind.Auto),
            7 => new YtDlpOptions { Mode = DownloadMode.ListFormats, Urls = [url] },
            _ => throw new YtDmException("Неизвестное действие."),
        };
    }

    private YtDlpOptions MakeVideo(string url) => new()
    {
        Mode = DownloadMode.Video,
        Urls = [url],
        MaxHeight = QualityHeights[QualityBox.SelectedIndex],
        Container = Container(),
    };

    private YtDlpOptions MakeVideoWithSubs(string url, SubsKind kind) => new()
    {
        Mode = DownloadMode.VideoWithSubs,
        Urls = [url],
        MaxHeight = QualityHeights[QualityBox.SelectedIndex],
        Container = Container(),
        Subs = kind,
        SubLangs = SubLangs(),
        SubFormat = SubFormats[SubFormatBox.SelectedIndex],
    };

    private YtDlpOptions MakeSubs(string url) => new()
    {
        Mode = DownloadMode.DownloadSubs,
        Urls = [url],
        Subs = SelectedSubsKind(),
        SubLangs = SubLangs(),
        SubFormat = SubFormats[SubFormatBox.SelectedIndex],
    };

    private string? Container() => FromBox(ContainerBox, Containers);

    private string SubLangs() => SubsLangBox.Text?.Trim() ?? "";

    /// <summary>Значение комбобокса; индекс 0 — «как есть» (null).</summary>
    private static string? FromBox(ComboBox box, string[] values) =>
        box.SelectedIndex == 0 ? null : values[box.SelectedIndex - 1];

    /// <summary>Тип субтитров из комбобокса (порядок совпадает с <see cref="SubsKind"/>).</summary>
    private SubsKind SelectedSubsKind() => (SubsKind)SubsKindBox.SelectedIndex;

    // ---- Запоминание параметров (IDEAS #6) ----

    /// <summary>Восстанавливает последние выбранные параметры из настроек; индексы обрезаются под актуальное число элементов.</summary>
    private void ApplyRememberedSelections()
    {
        QualityBox.SelectedIndex = ClampIndex(QualityBox, _settings.LastQualityIndex);
        ContainerBox.SelectedIndex = ClampIndex(ContainerBox, _settings.LastContainerIndex);
        AudioBox.SelectedIndex = ClampIndex(AudioBox, _settings.LastAudioIndex);
        ThumbBox.SelectedIndex = ClampIndex(ThumbBox, _settings.LastThumbIndex);
        SubsKindBox.SelectedIndex = ClampIndex(SubsKindBox, _settings.LastSubsKindIndex);
        SubFormatBox.SelectedIndex = ClampIndex(SubFormatBox, _settings.LastSubFormatIndex);
    }

    /// <summary>Сохраняет текущие индексы комбобоксов в настройки.</summary>
    private void RememberSelections()
    {
        _settings.LastQualityIndex = QualityBox.SelectedIndex;
        _settings.LastContainerIndex = ContainerBox.SelectedIndex;
        _settings.LastAudioIndex = AudioBox.SelectedIndex;
        _settings.LastThumbIndex = ThumbBox.SelectedIndex;
        _settings.LastSubsKindIndex = SubsKindBox.SelectedIndex;
        _settings.LastSubFormatIndex = SubFormatBox.SelectedIndex;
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
        StartButton.IsEnabled = !running;
        CancelButton.IsEnabled = running;
        ModeBox.IsEnabled = !running;
        OpenFolderButton.IsEnabled = !running;
        SettingsButton.IsEnabled = !running;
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
            // Перечитываем настройки и подставляем значения в форму.
            _settings = SettingsStore.Load();
            _service = new DownloadService(_settings);
            SubsLangBox.Text = _settings.SubLangs;
            ApplyRememberedSelections();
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

        // 3. Тихое автообновление yt-dlp — в фоне, ошибки проглатываем.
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