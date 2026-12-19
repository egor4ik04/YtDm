using System;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using YtDm.Core;

namespace YtDm.App;

/// <summary>
/// Диалог «Инструменты не найдены»: скачивает yt-dlp (nightly), ffmpeg и deno
/// в каталог инструментов юзера (bootstrap по образцу setup.bat/setup.sh) с
/// прогрессом. Открывается главным окном при запуске, если
/// <see cref="YtDlpLocator.Locate()"/> вернул null. После установки
/// перепроверяет локатор и закрывается — приложение продолжает без рестарта.
/// </summary>
public partial class ToolsDialog : Window
{
    private CancellationTokenSource? _cts;

    /// <summary>True, если после действий юзера инструменты найдены.</summary>
    public bool ToolsAvailable { get; private set; }

    public ToolsDialog()
    {
        InitializeComponent();
        // Закрытие окна (в т.ч. крестиком) отменяет идущее скачивание.
        Closed += (_, _) => _cts?.Cancel();
    }

    private async void OnDownloadClick(object? sender, RoutedEventArgs e)
    {
        DownloadButton.IsEnabled = false;
        RecheckButton.IsEnabled = false;
        InstallProgress.IsVisible = true;
        InstallProgress.Value = 0;
        StatusText.IsVisible = true;
        StatusText.Text = "Скачивание инструментов...";

        _cts = new CancellationTokenSource();
        try
        {
            // Прогресс приходит из фонового потока — маршалим в UI.
            await ToolInstaller.InstallAllAsync(
                progress => Dispatcher.UIThread.Post(() =>
                {
                    StatusText.Text =
                        $"{progress.Stage} — {progress.Percent:F0}% " +
                        $"(шаг {progress.StepIndex}/{progress.StepCount})";
                    InstallProgress.Value =
                        (progress.StepIndex - 1 + progress.Percent / 100) / progress.StepCount * 100;
                }),
                _cts.Token);

            StatusText.Text = "Инструменты установлены. Проверяю...";
            ToolsAvailable = YtDlpLocator.Locate() is not null;
            Close();
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Скачивание отменено.";
            ResetButtons();
        }
        catch (YtDmException ex)
        {
            StatusText.Text = ex.Message;
            ResetButtons();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ошибка: " + ex.Message;
            ResetButtons();
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
        }
    }

    /// <summary>Юзер мог установить инструменты вручную — перепроверяем локатор.</summary>
    private void OnRecheckClick(object? sender, RoutedEventArgs e)
    {
        ToolsAvailable = YtDlpLocator.Locate() is not null;
        if (ToolsAvailable)
        {
            Close();
        }
        else
        {
            StatusText.IsVisible = true;
            StatusText.Text = "Инструменты всё ещё не найдены. Скачай их или установи вручную.";
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        Close();
    }

    private void ResetButtons()
    {
        DownloadButton.IsEnabled = true;
        RecheckButton.IsEnabled = true;
    }
}