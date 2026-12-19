namespace YtDm.Core;

/// <summary>Тип субтитров: обычные, автоматические или оба.</summary>
public enum SubsKind
{
    /// <summary>Обычные (созданные вручную) субтитры.</summary>
    Regular,

    /// <summary>Автоматические (автогенерированные) субтитры.</summary>
    Auto,

    /// <summary>И обычные, и автоматические.</summary>
    Both,
}