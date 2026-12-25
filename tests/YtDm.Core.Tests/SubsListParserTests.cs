using YtDm.Core;

namespace YtDm.Core.Tests;

/// <summary>
/// Разбор вывода <c>--list-subs</c> (<see cref="SubsListParser"/>): секции
/// обычных/автоматических субтитров, колонки режутся позициями из заголовка
/// таблицы, имя чистится («English, English, unknown» → «English»), фильтр
/// по <see cref="SubsKind"/>, дедупликация языков между секциями.
/// </summary>
public class SubsListParserTests
{
    // Колонки таблицы (как выравнивает yt-dlp): имя — с 10-й позиции,
    // форматы — после самой длинной ячейки колонки имён.
    private const int NameCol = 10;
    private const int FormatsCol = 20;

    private static string Header(int formatsCol = FormatsCol) =>
        "Language".PadRight(NameCol) + "Name".PadRight(formatsCol - NameCol) + "Formats";

    private static string Row(string code, string name, string formats, int formatsCol = FormatsCol) =>
        code.PadRight(NameCol) + name.PadRight(formatsCol - NameCol) + formats;

    [Fact]
    public void Parse_RegularSection()
    {
        var lines = new List<string>
        {
            "[info] Available subtitles for abc123:",
            Header(),
            Row("en", "English", "vtt, ttml"),
            Row("fr", "French", "vtt"),
            "",
        };

        var result = SubsListParser.Parse(lines, SubsKind.Regular);

        Assert.Equal([new SubsLangInfo("en", "English"), new SubsLangInfo("fr", "French")], result);
    }

    [Fact]
    public void Parse_AutoSection_NameCleaned()
    {
        // «English, English, unknown» → «English»: повторы сворачиваются,
        // «unknown» отбрасывается.
        int formatsCol = NameCol + "English, English, unknown".Length + 3;
        var lines = new List<string>
        {
            "[info] Available automatic captions for abc123:",
            Header(formatsCol),
            Row("en", "English, English, unknown", "vtt", formatsCol),
            "",
        };

        var result = SubsListParser.Parse(lines, SubsKind.Auto);

        Assert.Equal([new SubsLangInfo("en", "English")], result);
    }

    [Fact]
    public void Parse_FilterByKind()
    {
        var lines = new List<string>
        {
            "[info] Available automatic captions for abc123:",
            Header(),
            Row("en", "English", "vtt"),
            "[info] Available subtitles for abc123:",
            Header(),
            Row("de", "German", "vtt"),
            "",
        };

        Assert.Equal(["en"], SubsListParser.Parse(lines, SubsKind.Auto).Select(r => r.Code));
        Assert.Equal(["de"], SubsListParser.Parse(lines, SubsKind.Regular).Select(r => r.Code));
        Assert.Equal(["en", "de"], SubsListParser.Parse(lines, SubsKind.Both).Select(r => r.Code));
    }

    [Fact]
    public void Parse_Both_DedupAndFillNameFromOtherSection()
    {
        // Язык встречается в обеих секциях: дубликат не плодим; если у
        // первого встреченного имя пустое (в авто-секции бывает) — берём
        // имя из другой секции.
        var lines = new List<string>
        {
            "[info] Available automatic captions for abc123:",
            Header(),
            Row("en", "unknown", "vtt"),
            "[info] Available subtitles for abc123:",
            Header(),
            Row("en", "English", "vtt"),
            "",
        };

        var result = SubsListParser.Parse(lines, SubsKind.Both);

        Assert.Equal([new SubsLangInfo("en", "English")], result);
    }

    [Fact]
    public void Parse_TableEnds_AtBlankLineOrServiceLine()
    {
        var lines = new List<string>
        {
            "[info] Available subtitles for abc123:",
            Header(),
            Row("en", "English", "vtt"),
            "",                                  // конец таблицы
            Row("fr", "French", "vtt"),          // после конца — игнорируется
            "[download]  42.3% of 1MiB",         // служебная строка — тоже конец
            Row("de", "German", "vtt"),
        };

        var result = SubsListParser.Parse(lines, SubsKind.Regular);

        Assert.Equal(["en"], result.Select(r => r.Code));
    }

    [Fact]
    public void Parse_NoSections_Empty()
    {
        var lines = new List<string> { "не тот вывод", "", "[download] 100%" };

        Assert.Empty(SubsListParser.Parse(lines, SubsKind.Both));
    }
}
