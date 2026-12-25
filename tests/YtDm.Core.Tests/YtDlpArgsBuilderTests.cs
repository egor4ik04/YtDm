using YtDm.Core;

namespace YtDm.Core.Tests;

/// <summary>
/// Пресеты аргументов yt-dlp (<see cref="YtDlpArgsBuilder"/>): качество,
/// контейнер, аудио, субтитры, превью, куки — оба режима (видео/плейлист)
/// и обе раскладки папок плейлиста. Ожидаемые пути строятся через
/// <see cref="Path.Combine"/>, чтобы тесты были независимы от ОС.
/// </summary>
public class YtDlpArgsBuilderTests
{
    private const string Downloads = @"C:\dl";

    private static string VideoTemplate(string downloads) =>
        Path.Combine(downloads, "video", "%(title)s [%(id)s].%(ext)s");

    private static string AudioTemplate(string downloads) =>
        Path.Combine(downloads, "audio", "%(title)s [%(id)s].%(ext)s");

    private static string SubsTemplate(string downloads) =>
        Path.Combine(downloads, "subs", "%(title)s [%(id)s].%(ext)s");

    private static string ThumbsTemplate(string downloads) =>
        Path.Combine(downloads, "thumbs", "%(title)s [%(id)s].%(ext)s");

    private static DownloadOrder Order(
        OrderItems items,
        int? maxHeight = null,
        string? container = null,
        string? audioFormat = null,
        string? thumbFormat = null,
        SubsKind subs = SubsKind.Regular,
        string subLangs = "ru,en",
        string subFormat = "best",
        bool subsInVideoFolder = true,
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
            SubsInVideoFolder = subsInVideoFolder,
            CookiesBrowser = cookiesBrowser,
        };

    // --- Общие аргументы всех прогонов ---

    [Fact]
    public void VideoMode_CommonArgs()
    {
        var run = Assert.Single(YtDlpArgsBuilder.BuildRuns(Order(OrderItems.Video), Downloads));

        Assert.Equal("video", run.Folder);
        Assert.Equal("Видео", run.Title);
        Assert.Contains("--newline", run.Args);
        Assert.Contains("--windows-filenames", run.Args);
        Assert.Contains("--no-playlist", run.Args);
    }

    [Fact]
    public void EmptyOrder_NoRuns()
    {
        Assert.Empty(YtDlpArgsBuilder.BuildRuns(Order(OrderItems.None), Downloads));
    }

    // --- Видео ---

    [Fact]
    public void Video_MaxQuality_ExactArgs()
    {
        var run = Assert.Single(YtDlpArgsBuilder.BuildRuns(Order(OrderItems.Video), Downloads));

        Assert.Equal(
        [
            "--newline",
            "--windows-filenames",
            "--no-playlist",
            "-f", "bestvideo+bestaudio/best",
            "--add-metadata",
            "-o", VideoTemplate(Downloads),
        ], run.Args);
    }

    [Theory]
    [InlineData(2160)]
    [InlineData(1080)]
    [InlineData(360)]
    public void Video_Quality_IsUpperBound(int maxHeight)
    {
        var run = Assert.Single(
            YtDlpArgsBuilder.BuildRuns(Order(OrderItems.Video, maxHeight: maxHeight), Downloads));

        var i = run.Args.IndexOf("-f");
        Assert.True(i >= 0);
        Assert.Equal(
            $"bestvideo[height<={maxHeight}]+bestaudio/best[height<={maxHeight}]",
            run.Args[i + 1]);
    }

    [Theory]
    [InlineData("mp4")]
    [InlineData("mkv")]
    [InlineData("webm")]
    public void Video_Container_MergeOutputFormat(string container)
    {
        var run = Assert.Single(
            YtDlpArgsBuilder.BuildRuns(
                Order(OrderItems.Video, container: container), Downloads));

        var i = run.Args.IndexOf("--merge-output-format");
        Assert.True(i >= 0);
        Assert.Equal(container, run.Args[i + 1]);
    }

    [Fact]
    public void Video_NoContainer_NoMergeFlag()
    {
        var run = Assert.Single(YtDlpArgsBuilder.BuildRuns(Order(OrderItems.Video), Downloads));

        Assert.DoesNotContain("--merge-output-format", run.Args);
    }

    // --- Аудио ---

    [Fact]
    public void Audio_AsIs_ExactArgs()
    {
        var run = Assert.Single(YtDlpArgsBuilder.BuildRuns(Order(OrderItems.Audio), Downloads));

        Assert.Equal("audio", run.Folder);
        Assert.Equal("Аудио", run.Title);
        Assert.Equal(
        [
            "--newline",
            "--windows-filenames",
            "--no-playlist",
            "-f", "bestaudio/best",
            "--add-metadata",
            "-o", AudioTemplate(Downloads),
        ], run.Args);
    }

    [Theory]
    [InlineData("mp3")]
    [InlineData("m4a")]
    [InlineData("wav")]
    [InlineData("flac")]
    [InlineData("opus")]
    public void Audio_Recode_ExactArgs(string format)
    {
        var run = Assert.Single(
            YtDlpArgsBuilder.BuildRuns(
                Order(OrderItems.Audio, audioFormat: format), Downloads));

        Assert.Equal(
        [
            "--newline",
            "--windows-filenames",
            "--no-playlist",
            "-x",
            "--audio-format", format,
            "--audio-quality", "0",
            "--add-metadata",
            "--embed-thumbnail",
            "-o", AudioTemplate(Downloads),
        ], run.Args);
    }

    // --- Субтитры ---

    [Fact]
    public void Subs_WithoutVideo_SeparateRun()
    {
        var run = Assert.Single(
            YtDlpArgsBuilder.BuildRuns(Order(OrderItems.Subs), Downloads));

        Assert.Equal("subs", run.Folder);
        Assert.Equal("Субтитры", run.Title);
        Assert.Equal(
        [
            "--newline",
            "--windows-filenames",
            "--no-playlist",
            "--skip-download",
            "--write-subs",
            "--sub-langs", "ru,en,-live_chat",
            "--sub-format", "best",
            "-o", SubsTemplate(Downloads),
        ], run.Args);
    }

    [Theory]
    // alsoAuto — присутствует ли дополнительно --write-auto-subs (у Auto
    // основной флаг и есть авто-сабы).
    [InlineData(SubsKind.Regular, "--write-subs", false)]
    [InlineData(SubsKind.Auto, "--write-auto-subs", true)]
    [InlineData(SubsKind.Both, "--write-subs", true)]
    public void Subs_Kinds_Flags(SubsKind kind, string flag, bool alsoAuto)
    {
        var run = Assert.Single(
            YtDlpArgsBuilder.BuildRuns(Order(OrderItems.Subs, subs: kind), Downloads));

        Assert.Contains(flag, run.Args);
        Assert.Equal(alsoAuto, run.Args.Contains("--write-auto-subs"));
    }

    [Fact]
    public void Subs_LangsTrimmed_LiveChatSuffixAdded()
    {
        var run = Assert.Single(
            YtDlpArgsBuilder.BuildRuns(
                Order(OrderItems.Subs, subLangs: " de,fr "), Downloads));

        var i = run.Args.IndexOf("--sub-langs");
        Assert.True(i >= 0);
        Assert.Equal("de,fr,-live_chat", run.Args[i + 1]);
    }

    [Fact]
    public void Video_WithSubs_SameRun_WriteAndEmbed()
    {
        var run = Assert.Single(
            YtDlpArgsBuilder.BuildRuns(
                Order(OrderItems.Video | OrderItems.Subs), Downloads));

        // Субтитры с видео — отдельного прогона «subs» нет, всё в «video».
        Assert.Equal("video", run.Folder);
        Assert.Contains("--write-subs", run.Args);
        Assert.Contains("--embed-subs", run.Args);

        // Два -o: файл видео + отдельный файл субтитров (subtitle:…).
        var outputs = OutputsOf(run);
        Assert.Equal(2, outputs.Count);
        Assert.Equal(VideoTemplate(Downloads), outputs[0]);
        Assert.Equal("subtitle:" + VideoTemplate(Downloads), outputs[1]);
    }

    [Fact]
    public void Video_WithSubs_InSubsFolder_FlagOff()
    {
        var run = Assert.Single(
            YtDlpArgsBuilder.BuildRuns(
                Order(OrderItems.Video | OrderItems.Subs, subsInVideoFolder: false),
                Downloads));

        Assert.Equal(
            ["subtitle:" + SubsTemplate(Downloads)],
            OutputsOf(run).Skip(1));
    }

    [Fact]
    public void Video_WithSubs_Auto_SameRun()
    {
        var run = Assert.Single(
            YtDlpArgsBuilder.BuildRuns(
                Order(OrderItems.Video | OrderItems.Subs, subs: SubsKind.Auto), Downloads));

        Assert.Contains("--write-auto-subs", run.Args);
        Assert.Contains("--embed-subs", run.Args);
    }

    // --- Превью ---

    [Fact]
    public void Thumb_AsIs_ExactArgs()
    {
        var run = Assert.Single(
            YtDlpArgsBuilder.BuildRuns(Order(OrderItems.Thumb), Downloads));

        Assert.Equal("thumbs", run.Folder);
        Assert.Equal("Превью", run.Title);
        Assert.Equal(
        [
            "--newline",
            "--windows-filenames",
            "--no-playlist",
            "--skip-download",
            "--write-thumbnail",
            "-o", ThumbsTemplate(Downloads),
        ], run.Args);
    }

    [Theory]
    [InlineData("jpg")]
    [InlineData("png")]
    [InlineData("webp")]
    public void Thumb_WithFormat_Convert(string format)
    {
        var run = Assert.Single(
            YtDlpArgsBuilder.BuildRuns(
                Order(OrderItems.Thumb, thumbFormat: format), Downloads));

        var i = run.Args.IndexOf("--convert-thumbnails");
        Assert.True(i >= 0);
        Assert.Equal(format, run.Args[i + 1]);
    }

    // --- Комбинации и порядок прогонов ---

    [Fact]
    public void FullOrder_VideoSubsMerged_ThreeRuns()
    {
        var runs = YtDlpArgsBuilder.BuildRuns(
            Order(OrderItems.Video | OrderItems.Audio | OrderItems.Subs | OrderItems.Thumb),
            Downloads);

        // Видео+субтитры — один прогон «video»; аудио и превью — свои.
        Assert.Equal(["video", "audio", "thumbs"], runs.Select(r => r.Folder));
        Assert.Equal(["Видео", "Аудио", "Превью"], runs.Select(r => r.Title));
    }

    [Fact]
    public void AudioSubsThumb_NoVideo_ThreeRuns()
    {
        var runs = YtDlpArgsBuilder.BuildRuns(
            Order(OrderItems.Audio | OrderItems.Subs | OrderItems.Thumb), Downloads);

        Assert.Equal(["audio", "subs", "thumbs"], runs.Select(r => r.Folder));
    }

    // --- Куки (перенос проверок харнесса) ---

    private static readonly OrderItems FullItems =
        OrderItems.Video | OrderItems.Audio | OrderItems.Thumb;

    [Fact]
    public void Cookies_VideoMode_AllRuns()
    {
        var runs = YtDlpArgsBuilder.BuildRuns(
            Order(FullItems, cookiesBrowser: "edge"), Downloads);

        Assert.Equal(3, runs.Count);
        Assert.All(runs, run =>
        {
            Assert.Contains("--cookies-from-browser", run.Args);
            Assert.Contains("edge", run.Args);
        });
    }

    [Fact]
    public void Cookies_Disabled_NoFlag()
    {
        var runs = YtDlpArgsBuilder.BuildRuns(Order(FullItems), Downloads);

        Assert.All(runs, run => Assert.DoesNotContain("--cookies-from-browser", run.Args));
    }

    [Fact]
    public void Cookies_Playlist_AllRuns_BothLayouts()
    {
        var item = new PlaylistItem(1, "abc123", "Тест", "10:00");
        var playlistFolder = Path.Combine(Downloads, "playlists", "тест");

        var pool = YtDlpArgsBuilder.BuildPlaylistRuns(
            Order(FullItems, cookiesBrowser: "edge"), playlistFolder, item, 2,
            perItemFolders: false);
        var perItem = YtDlpArgsBuilder.BuildPlaylistRuns(
            Order(FullItems, cookiesBrowser: "edge"), playlistFolder, item, 2,
            perItemFolders: true);

        Assert.All(pool, run =>
        {
            Assert.Contains("--cookies-from-browser", run.Args);
            Assert.Contains("edge", run.Args);
        });
        Assert.All(perItem, run =>
        {
            Assert.Contains("--cookies-from-browser", run.Args);
            Assert.Contains("edge", run.Args);
        });
    }

    // --- Режим плейлиста ---

    [Fact]
    public void Playlist_CommonPool_NoNoPlaylist_TemplatesWithPrefix()
    {
        var item = new PlaylistItem(3, "abc123", "Тест", "10:00");
        var playlistFolder = Path.Combine(Downloads, "playlists", "тест");

        var runs = YtDlpArgsBuilder.BuildPlaylistRuns(
            Order(OrderItems.Video | OrderItems.Audio), playlistFolder, item,
            indexWidth: 3, perItemFolders: false);

        var video = Assert.Single(runs, r => r.Folder == "video");
        var audio = Assert.Single(runs, r => r.Folder == "audio");
        Assert.DoesNotContain("--no-playlist", video.Args);
        Assert.DoesNotContain("--no-playlist", audio.Args);

        // Префикс «NNN - » (ширина — indexWidth), шаблон без [id].
        var prefix = "003 - ";
        Assert.Equal(
            Path.Combine(playlistFolder, "video", prefix + "%(title)s.%(ext)s"),
            Assert.Single(OutputsOf(video)));
        Assert.Equal(
            Path.Combine(playlistFolder, "audio", prefix + "%(title)s.%(ext)s"),
            Assert.Single(OutputsOf(audio)));
    }

    [Fact]
    public void Playlist_PerItem_FoldersAndTemplates()
    {
        var item = new PlaylistItem(3, "abc123", "Тест", "10:00");
        var playlistFolder = Path.Combine(Downloads, "playlists", "тест");
        var itemFolder = Path.Combine(playlistFolder, "003 - Тест");

        var runs = YtDlpArgsBuilder.BuildPlaylistRuns(
            Order(OrderItems.Video | OrderItems.Audio | OrderItems.Subs),
            playlistFolder, item, indexWidth: 3, perItemFolders: true);

        // Все артефакты — в папке элемента (субтитры игнорируют «в папку с
        // видео»): в прогоне видео два -o — файл видео и отдельный файл
        // субтитров (штатный механизм yt-dlp «subtitle:…»).
        var video = Assert.Single(runs, r => r.Folder == "video");
        Assert.Equal(
        [
            Path.Combine(itemFolder, "%(title)s.%(ext)s"),
            "subtitle:" + Path.Combine(itemFolder, "%(title)s.%(ext)s"),
        ],
        OutputsOf(video));
        // Аудио при выбранном видео — суффикс « (аудио)» (баг 24.12.2026).
        var audio = Assert.Single(runs, r => r.Folder == "audio");
        Assert.Equal(
            Path.Combine(itemFolder, "%(title)s (аудио).%(ext)s"),
            Assert.Single(OutputsOf(audio)));
    }

    [Fact]
    public void Playlist_PerItem_AudioWithoutVideo_CleanName()
    {
        var item = new PlaylistItem(1, "abc123", "Тест", "10:00");
        var playlistFolder = Path.Combine(Downloads, "playlists", "тест");
        var itemFolder = Path.Combine(playlistFolder, "01 - Тест");

        var runs = YtDlpArgsBuilder.BuildPlaylistRuns(
            Order(OrderItems.Audio), playlistFolder, item,
            indexWidth: 2, perItemFolders: true);

        var audio = Assert.Single(runs, r => r.Folder == "audio");
        Assert.Equal(
            Path.Combine(itemFolder, "%(title)s.%(ext)s"),
            Assert.Single(OutputsOf(audio)));
    }

    [Fact]
    public void Playlist_PerItem_AudioWithVideo_CleanWithoutVideoSuffixOnlyWhenVideo()
    {
        // Без видео конфликт имён невозможен — имя чистое (даже с аудио-форматом).
        var item = new PlaylistItem(1, "abc123", "Тест", "10:00");
        var runs = YtDlpArgsBuilder.BuildPlaylistRuns(
            Order(OrderItems.Audio, audioFormat: "mp3"),
            Path.Combine(Downloads, "playlists", "тест"), item,
            indexWidth: 2, perItemFolders: true);

        var audio = Assert.Single(runs, r => r.Folder == "audio");
        Assert.DoesNotContain(
            audio.Args, arg => arg.Contains("(аудио)", StringComparison.Ordinal));
    }

    // --- Имя папки элемента ---

    [Theory]
    // Элемент во всех кейсах — с индексом 1 («001 - …», «01 - …», «0001 - …»).
    [InlineData(3, "Тест", "001 - Тест")]
    [InlineData(2, "Тест", "01 - Тест")]
    [InlineData(4, "", "0001 - abc123")]
    public void ItemFolderName_PaddingAndFallback(int width, string title, string expected)
    {
        var name = YtDlpArgsBuilder.ItemFolderName(
            new PlaylistItem(1, "abc123", title, null), width);

        Assert.Equal(expected, name);
    }

    [Fact]
    public void ItemFolderName_Sanitized()
    {
        // Недопустимый для ФС символ (отличается по ОС — берём из самой ОС).
        var invalid = Path.GetInvalidFileNameChars()[0];
        var name = YtDlpArgsBuilder.ItemFolderName(
            new PlaylistItem(1, "abc123", "A" + invalid + "B", null), 1);

        Assert.Equal("1 - A_B", name);
    }

    // --- Шаблон вывода режима «Видео» ---

    [Fact]
    public void OutputTemplate_Shape()
    {
        Assert.Equal(
            Path.Combine(Downloads, "video", "%(title)s [%(id)s].%(ext)s"),
            YtDlpArgsBuilder.OutputTemplate(Downloads, "video"));
    }

    /// <summary>Значения всех шаблонов вывода прогона (всех флагов <c>-o</c>),
    /// в порядке следования. В прогоне видео + субтитров их два.</summary>
    private static List<string> OutputsOf(YtDlpArgsBuilder.Run run)
    {
        var outputs = new List<string>();
        for (var i = 0; i < run.Args.Count; i++)
            if (run.Args[i] == "-o" && i + 1 < run.Args.Count)
                outputs.Add(run.Args[i + 1]);
        return outputs;
    }
}
