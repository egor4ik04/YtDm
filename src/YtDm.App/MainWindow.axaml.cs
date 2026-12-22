using System;
using System.Collections.Generic;
using System.Linq;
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
/// Главное окно: ссылка сверху + «заказ» из галочек артефактов (видео /
/// аудио / субтитры / превью). Галочка раскрывает свой раздел настроек
/// (выкл — раздел скрыт, не полупрозрачный); заказ применяется к ссылке,
/// сервис гоняет по одному процессу yt-dlp на предмет × ссылку. Ничего не
/// выбрано — кнопка «Скачать» заблокирована. В разделе субтитров — кнопка
/// «Найти доступные» (компактный список языков, клик добавляет в строку).
/// Опции загружаются между запусками, если в настройках включено
/// «Запоминать опции загрузки» (по умолчанию выкл — окно свежее).
/// </summary>
public partial class MainWindow : Window
{
    // Значения комбобоксов: индекс 0 = «как есть»/«максимум», дальше — по порядку.
    private static readonly int?[] QualityHeights = [null, 2160, 1440, 1080, 720, 480, 360];
    private static readonly string[] Containers = ["mp4", "mkv", "webm"];
    private static readonly string[] AudioFormats = ["mp3", "m4a", "wav", "flac", "opus"];
    private static readonly string[] ThumbFormats = ["jpg", "png", "webp"];
    private static readonly string[] SubFormats = ["srt", "vtt", "ttml", "best"];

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

    // Поиск доступных субтитров: свой CTS (кнопка «Найти доступные») и
    // флаг перепрополнения списка (клик по уже выбранному языку должен
    // работать — сбрасываем SelectedIndex под защитой флага).
    private CancellationTokenSource? _subsCts;
    private bool _subsListUpdating;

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

        // Языки субтитров и «В папку с видео» — всегда из настроек (это
        // настройки, не состояние заказа). Остальное — свежее или последний
        // заказ, по тумблеру.
        SubsLangBox.Text = _settings.SubLangs;
        SubsInVideoCheck.IsChecked = _settings.SubsInVideoFolder;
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

    /// <summary>Ничего не выбрано → «Скачать» заблокирована.</summary>
    private void UpdateStartEnabled()
        => StartButton.IsEnabled = SelectedItems() != OrderItems.None;

    private void OnUrlTextChanged(object? sender, TextChangedEventArgs e)
        => UpdateFindSubsEnabled();

    /// <summary>«Найти доступные»: пуста ссылка или идёт загрузка — неактивна.</summary>
    private void UpdateFindSubsEnabled()
        => FindSubsButton.IsEnabled =
            _cts is null && (UrlBox.Text?.Trim() ?? "").Length > 0;

    // ---- Запуск ----

    private async void OnStartClick(object? sender, RoutedEventArgs e)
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

        try
        {
            var failed = await _service.RunAsync(
                order,
                line => Dispatcher.UIThread.Post(() => AppendLine(line)),
                _cts.Token);

            AppendLine(failed == 0
                ? "Готово: все загрузки завершились успешно."
                : $"Готово с ошибками: прогонов с ошибкой — {failed}.");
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
            var found = await _service.ListSubsAsync(url, kind, _subsCts.Token);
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
        StartButton.IsEnabled = !running && SelectedItems() != OrderItems.None;
        CancelButton.IsEnabled = running;
        VideoCheck.IsEnabled = !running;
        AudioCheck.IsEnabled = !running;
        SubsCheck.IsEnabled = !running;
        SubsInVideoCheck.IsEnabled = !running && VideoCheck.IsChecked == true;
        ThumbCheck.IsEnabled = !running;
        FindSubsButton.IsEnabled = !running && (UrlBox.Text?.Trim() ?? "").Length > 0;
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
            // Перечитываем настройки; языки субтитров — всегда из настроек.
            // Заказ подставляем, если тумблер запоминания включён (юзер мог
            // включить его только что); выключен — текущая форма не трогаем.
            _settings = SettingsStore.Load();
            _service = new DownloadService(_settings);
            SubsLangBox.Text = _settings.SubLangs;
            SubsInVideoCheck.IsChecked = _settings.SubsInVideoFolder;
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