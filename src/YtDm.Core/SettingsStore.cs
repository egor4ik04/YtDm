using System.Text.Json;

namespace YtDm.Core;

/// <summary>Чтение/запись settings.json в каталоге данных юзера.</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(AppPaths.DataDirectory, "settings.json");

    /// <summary>Загружает настройки; при отсутствии/ошибке — дефолтные.</summary>
    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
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
    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, JsonOptions));
    }
}