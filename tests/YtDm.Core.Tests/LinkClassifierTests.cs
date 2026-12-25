using YtDm.Core;

namespace YtDm.Core.Tests;

/// <summary>
/// Разбор формы ссылки (<see cref="LinkClassifier"/>): тип ссылки, id
/// плейлиста, несоответствие режиму, нормализация к /playlist?list=Y.
/// Знает только форму YouTube-ссылок; прочие адреса — Unknown.
/// </summary>
public class LinkClassifierTests
{
    // --- Classify ---

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc123", LinkKind.Video)]
    [InlineData("https://youtube.com/watch?v=abc123", LinkKind.Video)]
    [InlineData("https://m.youtube.com/watch?v=abc123", LinkKind.Video)]
    [InlineData("https://music.youtube.com/watch?v=abc123", LinkKind.Video)]
    [InlineData("https://youtu.be/abc123", LinkKind.Video)]
    // youtu.be — всегда одиночное видео, даже с параметром ?list= (реализация).
    [InlineData("https://youtu.be/abc123?list=PLxyz", LinkKind.Video)]
    public void Classify_SingleVideo(string url, LinkKind expected)
    {
        Assert.Equal(expected, LinkClassifier.Classify(url));
    }

    [Theory]
    [InlineData("https://www.youtube.com/playlist?list=PLxyz", LinkKind.Playlist)]
    [InlineData("https://m.youtube.com/playlist?list=PLxyz", LinkKind.Playlist)]
    public void Classify_Playlist(string url, LinkKind expected)
    {
        Assert.Equal(expected, LinkClassifier.Classify(url));
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc&list=PLxyz", LinkKind.Mixed)]
    public void Classify_Mixed(string url, LinkKind expected)
    {
        Assert.Equal(expected, LinkClassifier.Classify(url));
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch")]                 // нет v
    [InlineData("https://www.youtube.com/playlist")]              // нет list
    [InlineData("https://www.youtube.com/")]                      // главная
    [InlineData("https://vimeo.com/12345")]                       // другая платформа
    [InlineData("https://example.com/watch?v=abc")]               // чужой хост
    [InlineData("не ссылка")]                                     // не URL
    [InlineData("")]
    public void Classify_Unknown(string url)
    {
        Assert.Equal(LinkKind.Unknown, LinkClassifier.Classify(url));
    }

    // --- ExtractPlaylistId ---

    [Theory]
    [InlineData("https://www.youtube.com/playlist?list=PLxyz", "PLxyz")]
    [InlineData("https://www.youtube.com/watch?v=abc&list=PLxyz", "PLxyz")]
    [InlineData("https://m.youtube.com/watch?v=abc&list=PLxyz", "PLxyz")]
    public void ExtractPlaylistId_FromListParam(string url, string expected)
    {
        Assert.Equal(expected, LinkClassifier.ExtractPlaylistId(url));
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc")]   // нет list
    [InlineData("https://vimeo.com/12345?list=PLxyz")]    // не YouTube
    [InlineData("не ссылка")]
    public void ExtractPlaylistId_Null(string url)
    {
        Assert.Null(LinkClassifier.ExtractPlaylistId(url));
    }

    // --- ModeMismatchError ---

    [Fact]
    public void ModeMismatch_PlaylistInVideoMode()
    {
        Assert.Equal(
            "Ссылка ведёт на плейлист. Переключи режим на «Плейлист».",
            LinkClassifier.ModeMismatchError(LinkKind.Playlist, playlistMode: false));
    }

    [Fact]
    public void ModeMismatch_VideoInPlaylistMode()
    {
        Assert.Equal(
            "Ссылка ведёт на одиночное видео. Переключи режим на «Видео».",
            LinkClassifier.ModeMismatchError(LinkKind.Video, playlistMode: true));
    }

    [Theory]
    [InlineData(LinkKind.Mixed, false)]    // смешанная — в оба режима
    [InlineData(LinkKind.Mixed, true)]
    [InlineData(LinkKind.Video, false)]    // профильный режим — ок
    [InlineData(LinkKind.Playlist, true)]
    [InlineData(LinkKind.Unknown, false)]  // Unknown передаётся yt-dlp как есть
    [InlineData(LinkKind.Unknown, true)]
    public void ModeMismatch_NullWhenFit(LinkKind kind, bool playlistMode)
    {
        Assert.Null(LinkClassifier.ModeMismatchError(kind, playlistMode));
    }

    // --- IsYouTubeUrl ---

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc", true)]
    [InlineData("https://youtube.com/playlist?list=PL", true)]
    [InlineData("https://music.youtube.com/watch?v=abc", true)]
    [InlineData("https://youtu.be/abc123", true)]
    [InlineData("https://vimeo.com/12345", false)]
    [InlineData("https://youtube.com.evil.example/watch", false)]
    [InlineData("не ссылка", false)]
    public void IsYouTubeUrl(string url, bool expected)
    {
        Assert.Equal(expected, LinkClassifier.IsYouTubeUrl(url));
    }

    // --- NormalizeToPlaylistUrl ---

    [Fact]
    public void Normalize_Mixed_BecomesPlaylistUrl()
    {
        Assert.Equal(
            "https://www.youtube.com/playlist?list=PLxyz",
            LinkClassifier.NormalizeToPlaylistUrl("https://www.youtube.com/watch?v=abc&list=PLxyz"));
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc")]   // без list — как есть
    [InlineData("https://vimeo.com/12345")]               // не YouTube — как есть
    public void Normalize_WithoutListId_Unchanged(string url)
    {
        Assert.Equal(url, LinkClassifier.NormalizeToPlaylistUrl(url));
    }
}
