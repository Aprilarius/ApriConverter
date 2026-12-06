namespace Apriconverter.Core;

/// <summary>Read-only purpose recipes, deliberately separate from the user's persisted catalog.</summary>
public sealed record BuiltInPreset(string Id, string Name, string Description, string Resolution, int Quality, bool NeedsTarget, int? FixedTargetMb = null, string Encoder = "libx264")
{
    public override string ToString() => Name;
    public PresetSettings Create(int? targetMegabytes = null)
    {
        if (NeedsTarget && targetMegabytes is not > 0)
            throw new ArgumentException("Введите целевой размер в мегабайтах.");
        var effectiveTarget = NeedsTarget ? targetMegabytes : FixedTargetMb;
        return new(0, Encoder, Quality, effectiveTarget, false,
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

    public static IReadOnlyList<BuiltInPreset> Platforms { get; } = Array.AsReadOnly(new[] {
        new BuiltInPreset("discord-10mb-v1", "Discord · до 10 МБ", "MP4 · H.264 / AAC128 · цель 9 МБ (запас под лимит 10 МБ) · до 1280×720 · HDR→SDR.", "1280 × 720", 24, false, FixedTargetMb: 9, Encoder: "auto"),
        new BuiltInPreset("discord-25mb-v1", "Discord · до 25 МБ", "MP4 · H.264 / AAC128 · цель 24 МБ (запас под лимит 25 МБ) · до 1920×1080 · HDR→SDR.", "1920 × 1080", 23, false, FixedTargetMb: 24, Encoder: "auto"),
        new BuiltInPreset("whatsapp-h264-v1", "WhatsApp · до 16 МБ", "MP4 · H.264 / AAC128 · цель 15 МБ · до 1280×720 · HDR→SDR.", "1280 × 720", 24, false, FixedTargetMb: 15, Encoder: "auto"),
        new BuiltInPreset("youtube-1080p-v1", "YouTube · 1080p", "MP4 · H.264 / AAC128 · высокое качество CRF19 · до 1920×1080 · HDR→SDR.", "1920 × 1080", 19, false, Encoder: "auto"),
        new BuiltInPreset("youtube-4k-v1", "YouTube · 4K", "MP4 · H.264 / AAC128 · высокое качество CRF18 · до 3840×2160 · HDR→SDR.", "3840 × 2160", 18, false, Encoder: "auto")
    });

    public static IReadOnlyList<BuiltInPreset> Extended { get; } = Array.AsReadOnly(All.Concat(Platforms).ToArray());
}
