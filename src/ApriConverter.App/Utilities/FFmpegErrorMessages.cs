using ApriConverter.App.Resources;
using ApriConverter.Core;

namespace ApriConverter.App.Utilities;

/// <summary>Localized text for each FFmpegErrorKind — kept out of ApriConverter.Core, which has
/// no dependency on (and shouldn't need one on) App.Resources.Strings. Previously
/// FFmpegErrorTranslator returned the final message directly, always in Russian regardless of
/// the selected UI language — this is the seam that fixes that while keeping the actual
/// pattern-matching logic in Core, where it belongs.</summary>
public static class FFmpegErrorMessages
{
    public static string For(FFmpegErrorKind kind) => kind switch
    {
        FFmpegErrorKind.FileNotFound => Strings.Error_FileNotFound,
        FFmpegErrorKind.CorruptedData => Strings.Error_CorruptedData,
        FFmpegErrorKind.MissingMoovAtom => Strings.Error_MissingMoovAtom,
        FFmpegErrorKind.PermissionDenied => Strings.Error_PermissionDenied,
        FFmpegErrorKind.UnrecognizedOption => Strings.Error_UnrecognizedOption,
        _ => Strings.Error_Generic
    };

    public static string Translate(string rawFFmpegOutput) => For(FFmpegErrorTranslator.Classify(rawFFmpegOutput));
}
