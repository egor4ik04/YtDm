using YtDm.Core;

namespace YtDm.Core.Tests;

/// <summary>
/// Разрешение папки загрузок (<see cref="AppPaths.ResolveDownloadsDirectory"/>):
/// из настроек либо дефолтная (Downloads\YtDm). Пути юзера не трогаются —
/// проверяется только логика выбора.
/// </summary>
public class AppPathsTests
{
    [Fact]
    public void Resolve_WithoutSetting_DefaultDownloads()
    {
        Assert.Equal(
            AppPaths.DefaultDownloadsDirectory,
            AppPaths.ResolveDownloadsDirectory(new AppSettings()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Resolve_BlankSetting_DefaultDownloads(string? folder)
    {
        Assert.Equal(
            AppPaths.DefaultDownloadsDirectory,
            AppPaths.ResolveDownloadsDirectory(new AppSettings { DownloadsFolder = folder }));
    }

    [Fact]
    public void Resolve_WithSetting_ReturnsIt()
    {
        const string custom = @"D:\Мои загрузки\YtDm";

        Assert.Equal(
            custom,
            AppPaths.ResolveDownloadsDirectory(new AppSettings { DownloadsFolder = custom }));
    }

    [Fact]
    public void DefaultDownloads_IsDownloadsYtDm()
    {
        // <профиль юзера>\Downloads\YtDm — независим от папки установки.
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads", "YtDm");

        Assert.Equal(expected, AppPaths.DefaultDownloadsDirectory);
    }
}
