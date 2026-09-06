namespace ApriConverter.Core;

public static class FFmpegErrorTranslator
{
    private static readonly (string Pattern, string Message)[] KnownPatterns =
    {
        ("No such file or directory", "Файл не найден или был перемещён."),
        ("Invalid data found when processing input", "Файл повреждён или формат не поддерживается."),
        ("moov atom not found", "Файл повреждён (отсутствует критическая структура контейнера)."),
        ("Permission denied", "Нет доступа к файлу — проверьте, не занят ли он другой программой."),
        ("Unrecognized option", "Внутренняя ошибка конфигурации кодирования.")
    };

    public static string Translate(string rawFFmpegOutput)
    {
        foreach (var (pattern, message) in KnownPatterns)
        {
            if (rawFFmpegOutput.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                return message;
        }

        return "Не удалось выполнить конвертацию. Подробности — в логах.";
    }
}
