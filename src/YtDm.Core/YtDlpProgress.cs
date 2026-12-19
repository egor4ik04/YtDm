using System.Globalization;
using System.Text.RegularExpressions;

namespace YtDm.Core;

/// <summary>Разбор строк вывода yt-dlp (режим --newline) для прогресса GUI.</summary>
public static partial class YtDlpProgress
{
    [GeneratedRegex(@"\[download\]\s+(?<percent>\d+(?:\.\d+)?)%")]
    private static partial Regex PercentRegex();

    /// <summary>
    /// Пытается извлечь процент выполнения из строки вывода
    /// (например, <c>[download]  42.3% of  123.45MiB at ...</c>).
    /// </summary>
    /// <returns>true — процент извлечён (0–100); false — строка не о прогрессе.</returns>
    public static bool TryParsePercent(string line, out double percent)
    {
        var match = PercentRegex().Match(line);
        if (match.Success &&
            double.TryParse(match.Groups["percent"].Value, CultureInfo.InvariantCulture, out var value))
        {
            percent = value;
            return true;
        }

        percent = 0;
        return false;
    }
}