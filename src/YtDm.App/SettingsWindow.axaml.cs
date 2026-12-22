using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Velopack;
using YtDm.Core;

namespace YtDm.App;

/// <summary>
/// Окно настроек: папка загрузок, языки субтитров, загрузка (тумблер
/// «Запоминать опции загрузки» — по умолчанию выкл), обновления (тумблер
/// автопроверки при запуске, ручная проверка + строка «Последняя проверка» с
/// результатом, включая ошибки — чтобы сбой проверки был виден, а не проглочен
/// молча; кнопка перехода в репозиторий) и инструменты (версии, кнопки
/// обновления каждого инструмента и общая, тумблер автообновления yt-dlp).
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly UpdateManager? _updates;

    // Кнопки отдельных инструментов (строятся динамически) — чтобы блокировать
    // их на время любой установки.
    private readonly List<Button> _toolButtons = [];

    private CancellationTokenSource? _toolsCts;

    public SettingsWindow(AppSettings settings, UpdateManager? updates)
    {
        _settings = settings;
        _updates = updates;
        InitializeComponent();
        FolderBox.Text = _settings.DownloadsFolder ?? "";
        SubLangsBox.Text = _settings.SubLangs;
        LastCheckText.Text = FormatLastCheck();
        AutoCheckToggle.IsChecked = _settings.AutoCheckUpdates;
        AutoUpdateYtDlpToggle.IsChecked = _settings.AutoUpdateYtDlp;
        RememberOptionsToggle.IsChecked = _settings.RememberDownloadOptions;

        Loaded += async (_, _) => await LoadToolsAsync();
        // Закрытие окна (в т.ч. крестиком) отменяет идущее скачивание инструментов.
        Closed += (_, _) => _toolsCts?.Cancel();
    }

    // ---- Обновления ----

    private string FormatLastCheck(string? result = null)
    {
        var head = _settings.LastUpdateCheck is { } time
            ? $"Последняя проверка: {time:dd.MM.yyyy HH:mm}"
            : "Последняя проверка: ещё не было";
        return result is null ? head : $"{head} — {result}";
    }

    private async void OnCheckUpdatesClick(object? sender, RoutedEventArgs e)
    {
        if (_updates is not { IsInstalled: true })
        {
            LastCheckText.Text = "Обновления недоступны — приложение не установлено через установщик";
            return;
        }

        // Время проверки фиксируем сразу (до сети): даже при зависшей проверке
        // строка «Последняя проверка» будет актуальной.
        _settings.LastUpdateCheck = DateTime.Now;
        SettingsStore.Save(_settings);
        LastCheckText.Text = FormatLastCheck("идёт проверка…");

        try
        {
            var update = await _updates.CheckForUpdatesAsync();
            if (update is null)
            {
                LastCheckText.Text = FormatLastCheck("новых версий не найдено");
            }
            else
            {
                LastCheckText.Text =
                    FormatLastCheck($"найдена версия {update.TargetFullRelease.Version}");
                await new UpdateDialog(_updates, update).ShowDialog<bool?>(this);
            }
        }
        catch (Exception ex)
        {
            LastCheckText.Text = FormatLastCheck("ошибка: " + ex.Message);
        }
    }

    /// <summary>Открывает страницу репозитория в браузере по умолчанию.</summary>
    private async void OnRepoClick(object? sender, RoutedEventArgs e)
    {
        var launcher = TopLevel.GetTopLevel(this)?.Launcher;
        if (launcher is not null)
        {
            await launcher.LaunchUriAsync(new Uri(MainWindow.RepositoryUrl));
        }
    }

    // ---- Инструменты ----

    /// <summary>Строки инструментов: версия либо «не установлен» + кнопка каждого инструмента.</summary>
    private async Task LoadToolsAsync()
    {
        var statuses = await ToolStatuses.ReadAllAsync();
        ToolsPanel.Children.Clear();
        _toolButtons.Clear();

        foreach (var status in statuses)
        {
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Margin = new Thickness(0, 2, 0, 2),
            };

            var text = new TextBlock
            {
                Text = status.Installed
                    ? $"{status.Name}: {status.Version ?? "версия неизвестна"}"
                    : $"{status.Name}: не установлен",
                VerticalAlignment = VerticalAlignment.Center,
            };

            var button = new Button
            {
                Content = status.Installed ? "Обновить" : "Скачать",
                MinWidth = 100,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            var name = status.Name;
            button.Click += (_, _) => _ = InstallToolsAsync(name);

            Grid.SetColumn(text, 0);
            Grid.SetColumn(button, 1);
            row.Children.Add(text);
            row.Children.Add(button);
            ToolsPanel.Children.Add(row);
            _toolButtons.Add(button);
        }
    }

    private async void OnUpdateAllToolsClick(object? sender, RoutedEventArgs e)
        => await InstallToolsAsync(name: null);

    /// <summary>
    /// Устанавливает/обновляет инструменты с прогрессом: <paramref name="name"/>
    /// — null для всех (ffmpeg пропускается, если уже установлен), иначе — один.
    /// </summary>
    private async Task InstallToolsAsync(string? name)
    {
        _toolsCts = new CancellationTokenSource();
        SetToolsBusy(true);
        ToolsProgress.IsVisible = true;
        ToolsProgress.Value = 0;

        try
        {
            if (name is null)
            {
                await ToolInstaller.InstallAllAsync(progress => Dispatcher.UIThread.Post(() =>
                {
                    ToolsStatusText.Text =
                        $"{progress.Stage} — {progress.Percent:F0}% " +
                        $"(шаг {progress.StepIndex}/{progress.StepCount})";
                    ToolsProgress.Value =
                        (progress.StepIndex - 1 + progress.Percent / 100) / progress.StepCount * 100;
                }), _toolsCts.Token);
            }
            else
            {
                await ToolInstaller.InstallAsync(name, progress => Dispatcher.UIThread.Post(() =>
                {
                    ToolsStatusText.Text = $"{progress.Stage} — {progress.Percent:F0}%";
                    ToolsProgress.Value = progress.Percent;
                }), _toolsCts.Token);
            }

            ToolsStatusText.Text = name is null
                ? "Инструменты установлены."
                : $"{name} обновлён(а).";
        }
        catch (OperationCanceledException)
        {
            ToolsStatusText.Text = "Скачивание отменено.";
        }
        catch (Exception ex)
        {
            ToolsStatusText.Text = "Ошибка: " + ex.Message;
        }
        finally
        {
            ToolsProgress.IsVisible = false;
            _toolsCts?.Dispose();
            _toolsCts = null;
            await LoadToolsAsync(); // обновляем версии
            SetToolsBusy(false);
        }
    }

    private void SetToolsBusy(bool busy)
    {
        UpdateAllToolsButton.IsEnabled = !busy;
        foreach (var button in _toolButtons)
        {
            button.IsEnabled = !busy;
        }
    }

    // ---- Папка, языки, сохранение ----

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null)
        {
            return;
        }

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Выбери папку загрузок",
            AllowMultiple = false,
        });

        if (folders.Count > 0)
        {
            FolderBox.Text = folders[0].Path.LocalPath;
        }
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var folder = FolderBox.Text?.Trim() ?? "";
        _settings.DownloadsFolder = folder.Length > 0 ? folder : null;

        var langs = SubLangsBox.Text?.Trim() ?? "";
        _settings.SubLangs = langs.Length > 0 ? langs : "ru,en";

        _settings.AutoCheckUpdates = AutoCheckToggle.IsChecked == true;
        _settings.AutoUpdateYtDlp = AutoUpdateYtDlpToggle.IsChecked == true;
        _settings.RememberDownloadOptions = RememberOptionsToggle.IsChecked == true;

        SettingsStore.Save(_settings);
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}