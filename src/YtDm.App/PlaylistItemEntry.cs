using System.ComponentModel;

namespace YtDm.App;

/// <summary>
/// Элемент плейлиста в ящике выбора (0.2.1): подпись «NNN. Название
/// (длительность)» и состояние галочки. IsSelected — двусторонняя привязка
/// к CheckBox в шаблоне списка; об изменении уведомляет окно (счётчик
/// выбора и кнопка «Скачать выбранное»).
/// </summary>
public sealed class PlaylistItemEntry(int index, string label) : INotifyPropertyChanged
{
    private bool _selected;

    /// <summary>Номер элемента в плейлисте (1-based).</summary>
    public int Index { get; } = index;

    /// <summary>Подпись в списке: «NNN. Название (длительность)».</summary>
    public string Label { get; } = label;

    /// <summary>Элемент отмечен на скачивание.</summary>
    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (_selected == value)
            {
                return;
            }

            _selected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}