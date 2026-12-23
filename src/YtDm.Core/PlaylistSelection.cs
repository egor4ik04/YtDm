using System.Globalization;
using System.Text.RegularExpressions;

namespace YtDm.Core;

/// <summary>
/// Набор выбранных элементов плейлиста (0.2.1): разбор строки вида
/// <c>1-10,15,20-30</c> — номера и диапазоны через запятую или пробел.
/// Дубликаты сворачиваются, проверка индексов — по числу элементов
/// плейлиста (1..total). Пустой набор («ничего не выбрано») —
/// <see cref="Empty"/>; весь плейлист — <see cref="All"/>.
/// </summary>
public sealed class PlaylistSelection
{
    private readonly HashSet<int> _indices;
    private readonly IReadOnlyList<int> _sorted;

    private PlaylistSelection(IEnumerable<int> indices)
    {
        _indices = new HashSet<int>(indices);
        _sorted = _indices.OrderBy(i => i).ToArray();
    }

    /// <summary>Пустой набор: ни один элемент не выбран.</summary>
    public static PlaylistSelection Empty { get; } = new([]);

    /// <summary>Число выбранных элементов.</summary>
    public int Count => _indices.Count;

    /// <summary>Выбранные индексы по возрастанию.</summary>
    public IReadOnlyList<int> Indices => _sorted;

    /// <summary>Выбран ли элемент с таким индексом.</summary>
    public bool Contains(int index) => _indices.Contains(index);

    /// <summary>Набор всех элементов плейлиста (1..total).</summary>
    public static PlaylistSelection All(int total)
    {
        var indices = new int[Math.Max(0, total)];
        for (var i = 0; i < indices.Length; i++)
        {
            indices[i] = i + 1;
        }

        return new PlaylistSelection(indices);
    }

    /// <summary>
    /// Набор из указанных индексов (дубликаты сворачиваются) — для UI:
    /// галочки чек-листа собирают произвольный набор номеров.
    /// </summary>
    public static PlaylistSelection FromIndices(IEnumerable<int> indices) => new(indices);

    /// <summary>Выбранные элементы плейлиста в исходном порядке.</summary>
    public IReadOnlyList<PlaylistItem> Select(IReadOnlyList<PlaylistItem> items) =>
        [.. items.Where(item => Contains(item.Index))];

    /// <summary>
    /// Разбирает строку выбора <c>1-10,15,20-30</c>: числа и диапазоны
    /// (меньший-больший через дефис), разделители — запятые и/или пробелы;
    /// пробелы вокруг дефиса допустимы (<c>3 - 5</c>). Дубликаты
    /// сворачиваются.
    /// </summary>
    /// <param name="text">Строка из поля ввода.</param>
    /// <param name="total">Число элементов плейлиста (индексы 1..total).</param>
    /// <exception cref="YtDmException">
    /// Пустой ввод, неверный синтаксис или номер/диапазон вне плейлиста.
    /// </exception>
    public static PlaylistSelection Parse(string text, int total)
    {
        if (total < 1)
        {
            throw new YtDmException("Плейлист пуст — выбирать нечего.");
        }

        var selected = new HashSet<int>();
        var pending = (int?)null;   // одиночное число, ещё не добавлено
        var rangeFrom = (int?)null; // левая граница диапазона, ждёт правую

        void FlushPending()
        {
            if (pending is not int number)
            {
                return;
            }

            if (number < 1 || number > total)
            {
                throw new YtDmException(
                    $"Номер {number} вне плейлиста: в нём {total} элементов.");
            }

            selected.Add(number);
            pending = null;
        }

        foreach (var token in Tokenize(text))
        {
            var isNumber = token.Length > 0 && token[0] is >= '0' and <= '9';

            if (isNumber)
            {
                if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
                {
                    throw new YtDmException(
                        $"Не разобрал «{token}»: укажи число или диапазон вида 5-10.");
                }

                if (rangeFrom is int from)
                {
                    // Правая граница диапазона.
                    if (from > value)
                    {
                        throw new YtDmException(
                            $"Диапазон {from}-{value} задан справа налево — укажи меньший номер первым.");
                    }

                    if (value > total)
                    {
                        throw new YtDmException(
                            $"Диапазон {from}-{value} вне плейлиста: в нём {total} элементов.");
                    }

                    for (var i = from; i <= value; i++)
                    {
                        selected.Add(i);
                    }

                    rangeFrom = null;
                }
                else
                {
                    // Одиночное число: предыдущее (если было) закрываем.
                    FlushPending();
                    pending = value;
                }

                continue;
            }

            if (token == "-")
            {
                if (pending is null)
                {
                    throw new YtDmException(
                        "Не разобрал «-»: укажи число или диапазон вида 5-10.");
                }

                var from = pending.Value;
                if (from < 1 || from > total)
                {
                    throw new YtDmException(
                        $"Номер {from} вне плейлиста: в нём {total} элементов.");
                }

                rangeFrom = from;
                pending = null;
                continue;
            }

            throw new YtDmException(
                $"Не разобрал «{token}»: укажи число или диапазон вида 5-10.");
        }

        if (rangeFrom is not null)
        {
            throw new YtDmException(
                "Неполный диапазон: укажи число или диапазон вида 5-10.");
        }

        FlushPending();

        if (selected.Count == 0)
        {
            throw new YtDmException("Не введено ни одного номера или диапазона.");
        }

        return new PlaylistSelection(selected);
    }

    /// <summary>
    /// Токены строки: последовательности цифр и «мусорные» куски
    /// (всё, кроме цифр, пробелов и запятых — включая «-»). Запятые и
    /// пробелы — разделители, в токены не попадают.
    /// </summary>
    private static IEnumerable<string> Tokenize(string text)
    {
        foreach (Match match in TokenRegex.Matches(text))
        {
            yield return match.Value;
        }
    }

    /// <summary>Регулярка токенизации: числа ([0-9]+) или не-числовой кусок.</summary>
    private static readonly Regex TokenRegex = new("[0-9]+|[^0-9\\s,]+", RegexOptions.Compiled);
}