using System.Text.Json;

namespace YtDm.Core;

/// <summary>Чтение/запись settings.json в каталоге данных юзера.</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private const string SettingsFileName = "settings.json";

    /// <summary>Загружает настройки; при отсутствии/ошибке — дефолтные.</summary>
    /// <param name="dataDirectory">
    /// Каталог данных; по умолчанию — путь юзера (<see cref="AppPaths.DataDirectory"/>).
    /// Параметр нужен автотестам (изолированный временный каталог).
    /// </param>
    public static AppSettings Load(string? dataDirectory = null)
    {
        var path = Path.Combine(dataDirectory ?? AppPaths.DataDirectory, SettingsFileName);
        try
        {
            if (File.Exists(path))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
                if (settings is not null)
                {
                    return settings;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // Повреждённый файл не должен ломать запуск — отдаём дефолты.
        }

        return new AppSettings();
    }

    /// <summary>Сохраняет настройки (создаёт каталог данных при необходимости).</summary>
    /// <param name="dataDirectory">
    /// Каталог данных; по умолчанию — путь юзера (<see cref="AppPaths.DataDirectory"/>).
    /// </param>
    public static void Save(AppSettings settings, string? dataDirectory = null)
    {
        var directory = dataDirectory ?? AppPaths.DataDirectory;
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, SettingsFileName),
            JsonSerializer.Serialize(settings, JsonOptions));
    }
}