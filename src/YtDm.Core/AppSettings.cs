using System;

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

    /// <summary>
    /// При выборе видео + субтитров вместе — писать файл субтитров в папку с
    /// видео (<c>video\</c>, рядом с видео; по умолчанию вкл) либо в
    /// <c>subs\</c> (выкл). Галочка «В папку с видео» в разделе субтитров
    /// главного окна. Настройка (не состояние заказа) — запоминается всегда,
    /// независимо от тумблера <see cref="RememberDownloadOptions"/>.
    /// </summary>
    public bool SubsInVideoFolder { get; set; } = true;

    /// <summary>
    /// Время последней проверки обновлений приложения (авто при запуске или
    /// ручная — кнопка в окне настроек). Отображается в настройках, чтобы
    /// строка «Последняя проверка» не была пустой.
    /// </summary>
    public DateTime? LastUpdateCheck { get; set; }

    // Настройки плейлиста (дизайн 22.12.2026): хранятся всегда — это
    // настройки, а не состояние заказа (в отличие от LastOrderItems и
    // индексов комбобоксов ниже).

    /// <summary>
    /// Последний режим главного окна: false — «Видео», true — «Плейлист».
    /// Переключатель в главном окне; запоминается между запусками.
    /// </summary>
    public bool PlaylistMode { get; set; }

    /// <summary>
    /// Раскладка папки плейлиста: false — общий пул
    /// <c>video\ audio\ subs\ thumbs\</c> с префиксом «NNN - » в именах
    /// файлов; true — папка на элемент <c>&lt;NNN - название&gt;</c>.
    /// Галочка в разделе плейлиста главного окна.
    /// </summary>
    public bool PlaylistPerItemFolders { get; set; }

    /// <summary>
    /// Пауза между видео плейлиста, секунд — минимум диапазона (по умолчанию
    /// 3). Поля «от» и «до» в разделе плейлиста главного окна; 0 — пауза
    /// выключена.
    /// </summary>
    public int PlaylistPauseMin { get; set; } = 3;

    /// <summary>
    /// Пауза между видео плейлиста, секунд — максимум диапазона (по умолчанию
    /// 8). Между видео выждаётся случайное число секунд из [min; max]; паузу
    /// видно в статусе, отменяется кнопкой «Отмена».
    /// </summary>
    public int PlaylistPauseMax { get; set; } = 8;

    /// <summary>
    /// Проверять обновления приложения при запуске (по умолчанию вкл).
    /// Тумблер в окне настроек («Обновления»); при выключенном автопроверка
    /// при запуске не выполняется (ручная кнопка работает всегда).
    /// </summary>
    public bool AutoCheckUpdates { get; set; } = true;

    /// <summary>
    /// Автообновлять yt-dlp при запуске (по умолчанию вкл), не чаще раза
    /// в день; тихо, без окон. Тумблер в настройках («Инструменты»).
    /// </summary>
    public bool AutoUpdateYtDlp { get; set; } = true;

    /// <summary>
    /// Время последнего успешного автообновления yt-dlp (порог «раз в день»);
    /// null — автоматически ещё не обновлялся.
    /// </summary>
    public DateTime? LastYtDlpAutoUpdate { get; set; }

    // Запоминание последних выбранных параметров (IDEAS #6, единая страница
    // настроек загрузки): индексы комбобоксов и набор предметов заказа
    // главного окна. Дефолты совпадают с XAML; при чтении индексы обрезаются
    // под актуальное число элементов.

    /// <summary>
    /// Запоминать опции загрузки между запусками (по умолчанию ВЫКЛ —
    /// решение юзера 21.12.2026): выкл — главное окно открывается свежим
    /// (все галочки сняты, значения — дефолты); вкл — восстанавливает
    /// последний заказ (галочки + параметры). Тумблер в окне настроек.
    /// Языки субтитров (<see cref="SubLangs"/>) запоминаются всегда —
    /// это настройка, а не состояние заказа.
    /// </summary>
    public bool RememberDownloadOptions { get; set; }

    /// <summary>
    /// Флаги предметов последнего заказа (<see cref="OrderItems"/>);
    /// сохраняются при нажатии «Скачать», если <see cref="RememberDownloadOptions"/> вкл.
    /// </summary>
    public int LastOrderItems { get; set; }

    /// <summary>Индекс комбобокса «Качество» (0 — максимум).</summary>
    public int LastQualityIndex { get; set; }

    /// <summary>Индекс комбобокса «Контейнер видео» (0 — как есть).</summary>
    public int LastContainerIndex { get; set; }

    /// <summary>Индекс комбобокса «Формат аудио» (0 — как есть).</summary>
    public int LastAudioIndex { get; set; }

    /// <summary>Индекс комбобокса «Формат превью» (0 — как есть).</summary>
    public int LastThumbIndex { get; set; }

    /// <summary>Индекс комбобокса «Тип субтитров» (0 — обычные).</summary>
    public int LastSubsKindIndex { get; set; }

    /// <summary>Индекс комбобокса «Формат субтитров» (3 — Best).</summary>
    public int LastSubFormatIndex { get; set; } = 3;

    /// <summary>
    /// Была ли включена опция «Куки из браузера» в последнем заказе
    /// (<c>--cookies-from-browser</c>). Галочка в главном окне.
    /// </summary>
    public bool LastCookiesEnabled { get; set; }

    /// <summary>Индекс комбобокса «Браузер» в последнем заказе (0 — Firefox).</summary>
    public int LastCookiesBrowserIndex { get; set; }

    // Позже (IDEAS #10): retries — число повторов при сетевых сбоях.
}