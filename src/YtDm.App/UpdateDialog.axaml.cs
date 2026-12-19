using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Velopack;

namespace YtDm.App;

/// <summary>
/// Диалог обновления: скачивание новой версии с прогрессом и
/// «Обновить и перезапустить» (Velopack закроет приложение, установит
/// обновление и перезапустит его; данные юзера не трогаются).
/// Открывается главным окном, когда найдена новая версия либо когда
/// обновление уже скачано и ждёт применения.
/// </summary>
public partial class UpdateDialog : Window
{
    private readonly UpdateManager _manager;
    private readonly UpdateInfo? _update;

    /// <param name="manager">Менеджер обновлений (создан вызывающей стороной).</param>
    /// <param name="update">
    /// Найденная новая версия; либо <c>null</c>, если обновление уже скачано
    /// и ожидает применения (<see cref="UpdateManager.UpdatePendingRestart"/>).
    /// </param>
    public UpdateDialog(UpdateManager manager, UpdateInfo? update)
    {
        InitializeComponent();
        _manager = manager;
        _update = update;

        var current = _manager.CurrentVersion?.ToString() ?? "неизвестна";
        if (update != null)
        {
            StatusText.Text =
                $"Доступна версия {update.TargetFullRelease.Version} (текущая — {current}). " +
                "Скачай и установи её.";
        }
        else
        {
            // Обновление уже скачано — осталось только применить и перезапуститься.
            var pending = _manager.UpdatePendingRestart;
            StatusText.Text =
                $"Обновление {pending?.Version} уже скачано. Перезапусти приложение, " +
                "чтобы установить его.";
            ApplyButton.IsEnabled = true;
        }
    }

    private async void OnDownloadClick(object? sender, RoutedEventArgs e)
    {
        if (_update == null)
        {
            return;
        }

        DownloadButton.IsEnabled = false;
        DownloadProgress.IsVisible = true;
        DownloadProgress.Value = 0;
        StatusText.Text = "Скачивание...";

        try
        {
            // Прогресс приходит из фонового потока (0–100) — маршалим в UI.
            await _manager.DownloadUpdatesAsync(_update, percent =>
                Dispatcher.UIThread.Post(() => DownloadProgress.Value = percent));

            StatusText.Text = "Загрузка завершена. Нажми «Обновить и перезапустить».";
            ApplyButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ошибка загрузки: " + ex.Message;
            DownloadProgress.IsVisible = false;
            DownloadButton.IsEnabled = true;
        }
    }

    private void OnApplyClick(object? sender, RoutedEventArgs e)
    {
        // Выход из приложения, установка обновления и перезапуск.
        // Для уже скачанного обновления (update == null) null — «применить
        // последнее скачанное».
        _manager.ApplyUpdatesAndRestart(_update?.TargetFullRelease);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}