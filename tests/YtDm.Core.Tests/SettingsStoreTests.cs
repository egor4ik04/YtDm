using YtDm.Core;

namespace YtDm.Core.Tests;

/// <summary>
/// Чтение/запись settings.json (<see cref="SettingsStore"/>): дефолты при
/// отсутствии файла, round-trip через JSON, устойчивость к повреждённому
/// файлу. Каталог данных внедряется параметром — тесты изолированы
/// временными каталогами и не трогают профиль юзера.
/// </summary>
public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dataDirectory =
        Path.Combine(Path.GetTempPath(), "ytdm-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }

    [Fact]
    public void Load_MissingFile_Defaults()
    {
        var settings = SettingsStore.Load(_dataDirectory);

        // Дефолты совпадают с XAML (см. AppSettings).
        Assert.Null(settings.DownloadsFolder);
        Assert.Equal("ru,en", settings.SubLangs);
        Assert.True(settings.SubsInVideoFolder);
        Assert.False(settings.PlaylistMode);
        Assert.False(settings.PlaylistPerItemFolders);
        Assert.Equal(3, settings.PlaylistPauseMin);
        Assert.Equal(8, settings.PlaylistPauseMax);
        Assert.True(settings.AutoCheckUpdates);
        Assert.True(settings.AutoUpdateYtDlp);
        Assert.False(settings.RememberDownloadOptions);
        Assert.Equal(0, settings.LastOrderItems);
        Assert.Equal(3, settings.LastSubFormatIndex);
        Assert.Null(settings.LastUpdateCheck);
        Assert.Null(settings.LastYtDlpAutoUpdate);
    }

    [Fact]
    public void Save_ThenLoad_RoundTrip()
    {
        var settings = new AppSettings
        {
            DownloadsFolder = @"D:\Загрузки\YtDm",
            SubLangs = "de,fr",
            SubsInVideoFolder = false,
            PlaylistMode = true,
            PlaylistPerItemFolders = true,
            PlaylistPauseMin = 5,
            PlaylistPauseMax = 15,
            AutoCheckUpdates = false,
            AutoUpdateYtDlp = false,
            RememberDownloadOptions = true,
            LastOrderItems = 15, // Video | Audio | Thumb
            LastSubFormatIndex = 1,
            LastUpdateCheck = new DateTime(2026, 12, 25, 10, 30, 0),
        };

        SettingsStore.Save(settings, _dataDirectory);
        var loaded = SettingsStore.Load(_dataDirectory);

        Assert.Equal(settings.DownloadsFolder, loaded.DownloadsFolder);
        Assert.Equal(settings.SubLangs, loaded.SubLangs);
        Assert.Equal(settings.SubsInVideoFolder, loaded.SubsInVideoFolder);
        Assert.Equal(settings.PlaylistMode, loaded.PlaylistMode);
        Assert.Equal(settings.PlaylistPerItemFolders, loaded.PlaylistPerItemFolders);
        Assert.Equal(settings.PlaylistPauseMin, loaded.PlaylistPauseMin);
        Assert.Equal(settings.PlaylistPauseMax, loaded.PlaylistPauseMax);
        Assert.Equal(settings.AutoCheckUpdates, loaded.AutoCheckUpdates);
        Assert.Equal(settings.AutoUpdateYtDlp, loaded.AutoUpdateYtDlp);
        Assert.Equal(settings.RememberDownloadOptions, loaded.RememberDownloadOptions);
        Assert.Equal(settings.LastOrderItems, loaded.LastOrderItems);
        Assert.Equal(settings.LastSubFormatIndex, loaded.LastSubFormatIndex);
        Assert.Equal(settings.LastUpdateCheck, loaded.LastUpdateCheck);
    }

    [Fact]
    public void Save_CreatesDirectory()
    {
        var nested = Path.Combine(_dataDirectory, "подпапка");

        SettingsStore.Save(new AppSettings(), nested);

        Assert.True(File.Exists(Path.Combine(nested, "settings.json")));
    }

    [Fact]
    public void Load_CorruptedFile_Defaults()
    {
        Directory.CreateDirectory(_dataDirectory);
        File.WriteAllText(
            Path.Combine(_dataDirectory, "settings.json"), "{ не json");

        var settings = SettingsStore.Load(_dataDirectory);

        // Повреждённый файл не ломает запуск — дефолты.
        Assert.Equal("ru,en", settings.SubLangs);
        Assert.Equal(3, settings.LastSubFormatIndex);
    }

    [Fact]
    public void Load_PartialJson_MissingFieldsAreDefaults()
    {
        Directory.CreateDirectory(_dataDirectory);
        File.WriteAllText(
            Path.Combine(_dataDirectory, "settings.json"),
            """{ "SubLangs": "de" }""");

        var settings = SettingsStore.Load(_dataDirectory);

        Assert.Equal("de", settings.SubLangs);
        Assert.Equal(8, settings.PlaylistPauseMax);   // остальные — дефолты
        Assert.True(settings.AutoCheckUpdates);
    }
}
