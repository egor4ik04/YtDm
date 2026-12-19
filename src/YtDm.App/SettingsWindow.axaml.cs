using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using YtDm.Core;

namespace YtDm.App;

/// <summary>Окно настроек: папка загрузок и языки субтитров.</summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    public SettingsWindow(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        FolderBox.Text = _settings.DownloadsFolder ?? "";
        SubLangsBox.Text = _settings.SubLangs;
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