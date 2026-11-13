namespace Apriconverter.Core;

/// <summary>Read-only purpose recipes, deliberately separate from the user's persisted catalog.</summary>
public sealed record BuiltInPreset(string Id, string Name, string Description, string Resolution, int Quality, bool NeedsTarget)
{
    public override string ToString() => Name;
    public PresetSettings Create(int? targetMegabytes = null)
    {
        if (NeedsTarget && targetMegabytes is not > 0)
            throw new ArgumentException("Введите целевой размер в мегабайтах.");
        return new(0, "libx264", Quality, NeedsTarget ? targetMegabytes : null, false,
            Resolution, "Same as source", "Balanced", false, true, null, false, null, 128, null);
    }
}

public static class BuiltInPresets
{
    public static IReadOnlyList<BuiltInPreset> All { get; } = Array.AsReadOnly(new[] {
        new BuiltInPreset("telegram-h264-v1", "Для Telegram", "MP4 · H.264 / AAC128 · CRF23 · до1280×720 без увеличения · исходные дорожки и частота кадров · HDR→SDR. Faststart. Отправка и лимиты сервиса не проверяются.", "1280 × 720", 23, false),
        new BuiltInPreset("phone-h264-v1", "Для телефона", "MP4 · H.264 / AAC128 · CRF23 · до1920×1080 без увеличения · исходные дорожки и частота кадров · HDR→SDR. Пропорции и ориентация сохраняются.", "1920 × 1080", 23, false),
        new BuiltInPreset("reduce-size-h264-v1", "Уменьшить размер", "MP4 · H.264 / AAC128 · исходное разрешение и частота кадров · все дорожки · HDR→SDR. Целевой размер задаётся вами; проверяется минимальный бюджет, результат приблизительный.", "Same as source", 23, true)
    });
}
