using System.Text.RegularExpressions;

namespace YtDm.Core;

/// <summary>Один язык из вывода <c>--list-subs</c>: код (например, <c>ru</c>) и имя.</summary>
public sealed record SubsLangInfo(string Code, string Name);

/// <summary>
/// Парсит вывод <c>--list-subs</c> yt-dlp. Секции озаглавлены строками
/// «[info] Available automatic captions for &lt;id&gt;:» (автоматические) и
/// «[info] Available subtitles for &lt;id&gt;:» (обычные); под ними таблица
/// «Language  Name  Formats». Колонки режутся ПОЗИЦИЯМИ из заголовка
/// таблицы: yt-dlp выравнивает их пробелами, и ширина колонки может равняться
/// длине заголовка (тогда между словами ONE пробел — сплит «2+ пробелов»
/// склеил бы код с именем, а имя с форматами). Имя чистится: повторяющиеся
/// части («English, English, …» в авто-секции) сворачиваются в одно,
/// «unknown» отбрасывается. Фильтр по <see cref="SubsKind"/>: Regular —
/// только обычные, Auto — только автоматические, Both — оба типа.
/// </summary>
public static partial class SubsListParser
{
    [GeneratedRegex(@"^\[info\] Available (automatic captions|subtitles) for ")]
    private static partial Regex SectionRegex();

    [GeneratedRegex(@" {2,}\S+")]
    private static partial Regex ColumnRegex();

    [GeneratedRegex(@"\S+")]
    private static partial Regex WordRegex();

    /// <summary>Разбирает строки вывода в список языков (с фильтром по типу).</summary>
    public static List<SubsLangInfo> Parse(IEnumerable<string> lines, SubsKind kind)
    {
        var result = new List<SubsLangInfo>();

        // 0 — вне секции, 1 — автоматические, 2 — обычные.
        var section = 0;
        var inTable = false;
        var nameStart = -1;
        var formatsStart = -1;

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();

            var match = SectionRegex().Match(line);
            if (match.Success)
            {
                section = match.Groups[1].Value == "automatic captions" ? 1 : 2;
                inTable = false;
                nameStart = formatsStart = -1;
                continue;
            }

            if (section == 0 || !Wanted(kind, section))
            {
                continue;
            }

            // Заголовок таблицы «Language  Name  Formats» — запоминаем позиции
            // колонок Name и Formats, дальше идут строки данных.
            if (!inTable)
            {
                if (line.StartsWith("Language", StringComparison.Ordinal))
                {
                    inTable = true;
                    (nameStart, formatsStart) = ColumnStarts(line);
                }
                continue;
            }

            // Конец таблицы: пустая строка или служебная строка ([info]/[download]/...).
            if (line.Length == 0 || line.StartsWith('['))
            {
                inTable = false;
                continue;
            }

            var (code, name) = SplitRow(line, nameStart, formatsStart);
            if (code.Length == 0)
            {
                continue;
            }

            // Один язык может встречаться в обеих секциях (тип «оба»):
            // дубликаты не плодим; если у первого встреченного имя пустое
            // (в авто-секции бывает), берём имя из другой секции.
            var existing = result.FindIndex(r => r.Code == code);
            if (existing < 0)
            {
                result.Add(new SubsLangInfo(code, name));
            }
            else if (result[existing].Name.Length == 0 && name.Length > 0)
            {
                result[existing] = new SubsLangInfo(code, name);
            }
        }

        return result;
    }

    /// <summary>
    /// Начальные позиции колонок Name и Formats по заголовку таблицы.
    /// Заголовок всегда «Language  Name  Formats» (между словами может быть
    /// ОДИН пробел — если ширина колонки Language равна 8). Если заголовок
    /// неожиданной структуры — (-1, -1): строки режутся наивным сплитом.
    /// </summary>
    private static (int Name, int Formats) ColumnStarts(string header)
    {
        var words = WordRegex().Matches(header);
        return words.Count >= 3
            ? (words[1].Index, words[2].Index)
            : (-1, -1);
    }

    /// <summary>
    /// Строка данных таблицы: код — до колонки Name, имя — между колонками
    /// Name и Formats. При неизвестном заголовке (-1) — наивный сплит «2+ пробелов».
    /// </summary>
    private static (string Code, string Name) SplitRow(string line, int nameStart, int formatsStart)
    {
        if (nameStart < 0)
        {
            var columns = ColumnRegex().Split(line);
            return (columns[0], CleanName(columns.Length > 1 ? columns[1] : ""));
        }

        var code = Slice(line, 0, nameStart).Trim();
        var name = CleanName(Slice(line, nameStart, formatsStart));
        return (code, name);
    }

    /// <summary>Подстрока [start, end); конец &lt; 0 или за пределами — до конца строки.</summary>
    private static string Slice(string line, int start, int end)
    {
        if (start >= line.Length)
        {
            return "";
        }
        return end < 0 || end > line.Length || end <= start
            ? line[start..]
            : line[start..end];
    }

    /// <summary>
    /// Чистит имя языка: «English, English, …, unknown» → «English»,
    /// «Abkhazian from English» — без изменений.
    /// </summary>
    private static string CleanName(string name)
    {
        var parts = name
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !p.Equals("unknown", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        return string.Join(", ", parts);
    }

    private static bool Wanted(SubsKind kind, int section) => kind switch
    {
        SubsKind.Regular => section == 2,
        SubsKind.Auto => section == 1,
        _ => true, // Both
    };
}