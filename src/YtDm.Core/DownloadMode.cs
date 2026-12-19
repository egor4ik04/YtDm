namespace YtDm.Core;

/// <summary>
/// Режимы скачивания — зеркало пунктов меню GUI. GUI сопоставляет
/// свой пункт меню с режимом + параметрами <see cref="YtDlpOptions"/>.
/// </summary>
public enum DownloadMode
{
    /// <summary>Видео + аудио. Качество — <see cref="YtDlpOptions.MaxHeight"/>, контейнер — <see cref="YtDlpOptions.Container"/>.</summary>
    Video,

    /// <summary>Видео + аудио + субтитры. Тип субтитров — <see cref="YtDlpOptions.Subs"/>.</summary>
    VideoWithSubs,

    /// <summary>Только аудио. <see cref="YtDlpOptions.AudioFormat"/> = null — «как есть», без перекодирования.</summary>
    Audio,

    /// <summary>Только превью. <see cref="YtDlpOptions.ThumbFormat"/> = null — «как есть», без конвертации.</summary>
    Thumb,

    /// <summary>Показать доступные субтитры. Тип — <see cref="YtDlpOptions.Subs"/>.</summary>
    ListSubs,

    /// <summary>Скачать субтитры. Тип — <see cref="YtDlpOptions.Subs"/>.</summary>
    DownloadSubs,

    /// <summary>Показать доступные форматы видео/аудио.</summary>
    ListFormats,
}