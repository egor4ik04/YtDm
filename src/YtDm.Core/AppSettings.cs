namespace YtDm.Core;

/// <summary>
/// Пользовательские настройки. Хранятся в JSON в каталоге данных юзера
/// (<c>%AppData%\YtDm</c> / <c>~/.local/share/YtDm</c>) — отдельно от папки
/// приложения, обновления их не трогают.
/// </summary>
public class AppSettings
{
    /// <summary>
    /// Папка загрузок. Пусто — дефолт: системная папка загрузок
    /// (<c>Downloads\YtDm</c>). Выбирается в окне настроек GUI.
    /// </summary>
    public string? DownloadsFolder { get; set; }

    /// <summary>
    /// Коды языков субтитров через запятую (например, <c>"ru,en"</c>),
    /// БЕЗ суффикса <c>,-live_chat</c> — его дописывает сборщик аргументов.
    /// </summary>
    public string SubLangs { get; set; } = "ru,en";

    // Позже (IDEAS #10): retries — число повторов при сетевых сбоях.
    // Позже (IDEAS #6): remembered-настройки (последние качество/форматы).
}