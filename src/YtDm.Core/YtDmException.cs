namespace YtDm.Core;

/// <summary>
/// Ошибка приложения. Сообщение — для пользователя, на русском (например,
/// «инструменты не найдены»). GUI показывает его без трассировки.
/// </summary>
public class YtDmException(string message) : Exception(message);