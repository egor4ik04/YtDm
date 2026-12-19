using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Velopack;
using YtDm.Core;

namespace YtDm.App;

/// <summary>
/// Окно настроек: папка загрузок, языки субтитров и проверка обновлений
/// (кнопка + строка «Последняя проверка» с результатом, включая ошибки —
/// чтобы сбой проверки был виден, а не проглочен молча).
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly UpdateManager? _updates;

    public SettingsWindow(AppSettings settings, UpdateManager? updates)
    {
        _settings = settings;
        _updates = updates;
        InitializeComponent();
        FolderBox.Text = _settings.DownloadsFolder ?? "";
        SubLangsBox.Text = _settings.SubLangs;
        LastCheckText.Text = FormatLastCheck();
    }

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

        SettingsStore.Save(_settings);
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}