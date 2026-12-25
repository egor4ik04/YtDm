using YtDm.Core;

namespace YtDm.Core.Tests;

/// <summary>
/// Разбор процента выполнения из строк вывода yt-dlp
/// (<see cref="YtDlpProgress.TryParsePercent"/>): формат
/// <c>[download]  NNN.N% of ...</c> — инвариантная культура (точка).
/// </summary>
public class ProgressTests
{
    [Theory]
    [InlineData("[download]  42.3% of  123.45MiB at 1.00MiB/s ETA 00:01", 42.3)]
    [InlineData("[download] 100% of 1.23MiB", 100)]
    [InlineData("[download]   0.1% of  5.00GiB at 10.00MiB/s ETA 09:59:59", 0.1)]
    [InlineData("[download]  42% of ~  100.00MiB", 42)]
    public void TryParsePercent_DownloadLine(string line, double expected)
    {
        Assert.True(YtDlpProgress.TryParsePercent(line, out var percent));
        Assert.Equal(expected, percent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[download]  12.34KiB at 100KiB/s ETA 00:00")]   // без процента
    [InlineData("42.3% of something")]                            // без [download]
    [InlineData("[download]  abc% of 1MiB")]                      // не число
    [InlineData("[download]")]
    public void TryParsePercent_NotProgress(string line)
    {
        Assert.False(YtDlpProgress.TryParsePercent(line, out var percent));
        Assert.Equal(0, percent);
    }
}
