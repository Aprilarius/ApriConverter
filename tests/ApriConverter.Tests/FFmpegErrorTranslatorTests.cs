using ApriConverter.Core;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegErrorTranslatorTests
{
    [Theory]
    [InlineData("in.mp4: No such file or directory", "Файл не найден или был перемещён.")]
    [InlineData("Invalid data found when processing input", "Файл повреждён или формат не поддерживается.")]
    [InlineData("moov atom not found", "Файл повреждён (отсутствует критическая структура контейнера).")]
    [InlineData("Permission denied", "Нет доступа к файлу — проверьте, не занят ли он другой программой.")]
    public void Translate_KnownPattern_ReturnsFriendlyMessage(string rawOutput, string expected)
    {
        FFmpegErrorTranslator.Translate(rawOutput).Should().Be(expected);
    }

    [Fact]
    public void Translate_UnknownError_ReturnsGenericFallback()
    {
        FFmpegErrorTranslator.Translate("some obscure internal ffmpeg error we've never seen")
            .Should().Be("Не удалось выполнить конвертацию. Подробности — в логах.");
    }
}
