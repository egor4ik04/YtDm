using YtDm.Core;

namespace YtDm.Core.Tests;

/// <summary>
/// Итоговый отчёт прогона плейлиста и опции заказа (<see cref="DownloadService"/>
/// — internal-швы через <c>InternalsVisibleTo</c>). Перенос проверок харнесса
/// отчёта (19/19): формат — настоящий, прогоны подменяются.
/// </summary>
public class ReportFormatTests
{
    private static DownloadOrder MakeOrder(
        OrderItems items,
        int? maxHeight = null,
        string? container = null,
        string? audioFormat = null,
        string? thumbFormat = null,
        SubsKind subs = SubsKind.Regular,
        string subLangs = "ru,en",
        string subFormat = "best",
        string? cookiesBrowser = null) =>
        new()
        {
            Items = items,
            MaxHeight = maxHeight,
            Container = container,
            AudioFormat = audioFormat,
            ThumbFormat = thumbFormat,
            Subs = subs,
            SubLangs = subLangs,
            SubFormat = subFormat,
            CookiesBrowser = cookiesBrowser,
        };

    // --- Опции заказа (FormatOrderOptions) ---

    [Fact]
    public void Options_FullOrder()
    {
        var options = DownloadService.FormatOrderOptions(MakeOrder(
            OrderItems.Video | OrderItems.Audio | OrderItems.Subs | OrderItems.Thumb,
            maxHeight: 1080,
            container: "mp4",
            audioFormat: "mp3",
            thumbFormat: "jpg"));

        Assert.Equal(
            "Опции заказа: Видео — до 1080p, контейнер MP4; Аудио — MP3; " +
            "Субтитры — обычные (ru,en), BEST; Превью — JPG",
            options);
    }

    [Fact]
    public void Options_VideoAsIs()
    {
        var options = DownloadService.FormatOrderOptions(MakeOrder(OrderItems.Video));

        Assert.Equal("Опции заказа: Видео — максимальное доступное", options);
    }

    [Fact]
    public void Options_AudioAndSubs()
    {
        var options = DownloadService.FormatOrderOptions(MakeOrder(
            OrderItems.Audio | OrderItems.Subs,
            audioFormat: "m4a",
            subs: SubsKind.Both,
            subLangs: "ru",
            subFormat: "srt"));

        Assert.Equal(
            "Опции заказа: Аудио — M4A; Субтитры — обычные и автоматические (ru), SRT",
            options);
    }

    [Fact]
    public void Options_CookiesLast()
    {
        var options = DownloadService.FormatOrderOptions(
            MakeOrder(OrderItems.Video, cookiesBrowser: "edge"));

        Assert.Equal(
            "Опции заказа: Видео — максимальное доступное; Куки — Edge",
            options);
    }

    // --- Строки отчёта (BuildRunReport) ---

    [Fact]
    public void Report_MixedStatuses()
    {
        var longTitle = new string('ы', 80);
        List<(int Index, string Title, string Artifact, bool Ok)> runs =
        [
            (1, "Первое видео", "Видео", true),
            (1, "Первое видео", "Аудио", false),
            (2, longTitle, "Превью", true),
        ];

        var report = DownloadService.BuildRunReport(
            MakeOrder(OrderItems.Video | OrderItems.Audio | OrderItems.Thumb), runs);

        Assert.Equal(8, report.Count);
        Assert.Equal("", report[0]);
        Assert.Equal("====== Итоговый отчёт ======", report[1]);
        Assert.Equal(
            "Опции заказа: Видео — максимальное доступное; Аудио — как есть; Превью — как есть",
            report[2]);
        Assert.Equal("[1] Первое видео — Видео: ✅", report[3]);
        Assert.Equal("[1] Первое видео — Аудио: ❌", report[4]);
        Assert.Equal("[2] " + new string('ы', 47) + "… — Превью: ✅", report[5]);
        Assert.Equal("Прогонов: 3, с ошибкой: 1.", report[6]);
        Assert.Equal("====== Конец отчёта ======", report[7]);
    }

    [Fact]
    public void Report_AllSuccessful()
    {
        List<(int Index, string Title, string Artifact, bool Ok)> runs =
        [
            (5, "Видео №5", "Видео", true),
        ];

        var report = DownloadService.BuildRunReport(MakeOrder(OrderItems.Video), runs);

        Assert.Equal("Прогонов: 1 — все завершились успешно.", report[4]);
    }

    // --- Сокращение названия (ShortenTitle) ---

    [Theory]
    [InlineData("", "")]
    [InlineData("Короткое", "Короткое")]
    public void ShortenTitle_UnderLimit(string title, string expected)
    {
        Assert.Equal(expected, DownloadService.ShortenTitle(title));
    }

    [Fact]
    public void ShortenTitle_Exactly48_Unchanged()
    {
        var title = new string('ы', 48);

        Assert.Equal(title, DownloadService.ShortenTitle(title));
    }

    [Fact]
    public void ShortenTitle_Longer_47PlusEllipsis()
    {
        var shortened = DownloadService.ShortenTitle(new string('ы', 49));

        Assert.Equal(new string('ы', 47) + "…", shortened);
    }

    // --- PlaylistRunSummary ---

    [Fact]
    public void Summary_ReportEmptyByDefault()
    {
        var summary = new PlaylistRunSummary(2, 1);

        Assert.Empty(summary.Report);
        Assert.Equal(2, summary.Downloaded);
        Assert.Equal(1, summary.Skipped);
    }
}
