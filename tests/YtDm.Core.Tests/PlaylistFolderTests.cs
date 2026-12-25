using YtDm.Core;

namespace YtDm.Core.Tests;

/// <summary>
/// Папка плейлиста (<see cref="PlaylistFolder"/>): санитизация имени и
/// подбор папки с маркером <c>.ytdm</c> (тот же плейлист — та же папка;
/// коллизия — «имя id», затем счётчик «имя 2»). Временные каталоги —
/// реальная файловая система, профиль юзера не затрагивается.
/// </summary>
public sealed class PlaylistFolderTests : IDisposable
{
    private readonly string _downloads =
        Path.Combine(Path.GetTempPath(), "ytdm-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_downloads))
        {
            Directory.Delete(_downloads, recursive: true);
        }
    }

    private static PlaylistInfo Playlist(string title, string id, string url = "https://youtube.com/playlist?list=X") =>
        new(id.Length > 0 ? $"https://www.youtube.com/playlist?list={id}" : url, id, title, []);

    // --- Sanitize ---

    [Fact]
    public void Sanitize_InvalidChars_Underscore()
    {
        // Недопустимый символ берём из самой ОС (на Windows это, например, «:»).
        var invalid = Path.GetInvalidFileNameChars()[0];

        Assert.Equal("A_B", PlaylistFolder.Sanitize("A" + invalid + "B"));
    }

    [Fact]
    public void Sanitize_ControlChars_Underscore()
    {
        // \u0001 (а не \x01B): \x в C# съедает до 4 hex-разрядов — «B»
        // ушёл бы в escape (\x01B == \x1B == ESC).
        Assert.Equal("A_B", PlaylistFolder.Sanitize("A\u0001B"));
    }

    [Theory]
    [InlineData("  имя  ", "имя")]
    [InlineData("имя...", "имя")]
    [InlineData("имя . ", "имя")]
    public void Sanitize_TrimEnds(string input, string expected)
    {
        Assert.Equal(expected, PlaylistFolder.Sanitize(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("...")]
    public void Sanitize_EmptyOrNull(string input)
    {
        Assert.Null(PlaylistFolder.Sanitize(input));
    }

    // --- ResolveFolder ---

    [Fact]
    public void ResolveFolder_CreatesFolderWithMarker()
    {
        var playlist = Playlist("Мой плейлист", "PLabc");

        var folder = PlaylistFolder.ResolveFolder(_downloads, playlist);

        Assert.Equal(
            Path.Combine(_downloads, "playlists", "Мой плейлист"), folder);
        Assert.True(Directory.Exists(folder));
        Assert.Equal("PLabc", File.ReadAllText(Path.Combine(folder, PlaylistFolder.MarkerFileName)));
    }

    [Fact]
    public void ResolveFolder_SamePlaylist_SameFolder()
    {
        var playlist = Playlist("Мой плейлист", "PLabc");

        var first = PlaylistFolder.ResolveFolder(_downloads, playlist);
        var second = PlaylistFolder.ResolveFolder(_downloads, playlist);

        // Повторный допуск не дублирует файлы: маркер совпал — та же папка.
        Assert.Equal(first, second);
    }

    [Fact]
    public void ResolveFolder_Collision_OtherPlaylist_AppendsId()
    {
        PlaylistFolder.ResolveFolder(_downloads, Playlist("Мой плейлист", "PLabc"));

        var other = PlaylistFolder.ResolveFolder(_downloads, Playlist("Мой плейлист", "PLxyz"));

        Assert.Equal(
            Path.Combine(_downloads, "playlists", "Мой плейлист PLxyz"), other);
        Assert.Equal("PLxyz", File.ReadAllText(Path.Combine(other, PlaylistFolder.MarkerFileName)));
    }

    [Fact]
    public void ResolveFolder_FurtherCollision_Counter()
    {
        PlaylistFolder.ResolveFolder(_downloads, Playlist("Мой плейлист", "PLabc"));

        // «имя id» тоже занято ЧУЖИМ маркером (папку когда-то занял другой
        // плейлист с таким именем) — остаётся счётчик «имя 2».
        var occupied = Path.Combine(
            _downloads, PlaylistFolder.RootFolderName, "Мой плейлист PLdef");
        Directory.CreateDirectory(occupied);
        File.WriteAllText(Path.Combine(occupied, PlaylistFolder.MarkerFileName), "PLother");

        var third = PlaylistFolder.ResolveFolder(_downloads, Playlist("Мой плейлист", "PLdef"));

        Assert.Equal(
            Path.Combine(_downloads, "playlists", "Мой плейлист 2"), third);
        Assert.Equal("PLdef", File.ReadAllText(Path.Combine(third, PlaylistFolder.MarkerFileName)));
    }

    [Fact]
    public void ResolveFolder_NonYouTube_MarkerIsUrl()
    {
        var playlist = Playlist("Чужой", id: "", url: "https://example.com/playlists/1");

        var folder = PlaylistFolder.ResolveFolder(_downloads, playlist);

        Assert.Equal("https://example.com/playlists/1",
            File.ReadAllText(Path.Combine(folder, PlaylistFolder.MarkerFileName)));

        // Тот же плейлист повторно — та же папка (маркер = ссылка).
        Assert.Equal(folder, PlaylistFolder.ResolveFolder(_downloads, playlist));
    }

    [Fact]
    public void ResolveFolder_NoTitle_DatePlaceholder()
    {
        var playlist = Playlist("", "PLabc");

        var folder = PlaylistFolder.ResolveFolder(_downloads, playlist);

        // Заглушка «Плейлист <yyyy-MM-dd>» — имя начинается с неё.
        Assert.StartsWith("Плейлист ", Path.GetFileName(folder));
        Assert.Equal("PLabc", File.ReadAllText(Path.Combine(folder, PlaylistFolder.MarkerFileName)));
    }
}
