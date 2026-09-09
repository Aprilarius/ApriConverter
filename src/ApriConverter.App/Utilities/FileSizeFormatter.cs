using System.Globalization;

namespace ApriConverter.App.Utilities;

/// <summary>Single source of truth for "842 MB" / "1.2 GB" style byte formatting — previously
/// duplicated in BytesToSizeConverter and JobItemViewModel.FormatSize, both missing a KB tier.
/// Any file under 1 MB (a short clip, a small audio file, most test fixtures) rounded to "0 MB"
/// with the old F0-on-MB formatting, which reads as broken rather than just small.</summary>
public static class FileSizeFormatter
{
    private const double Kb = 1024.0;
    private const double Mb = Kb * 1024.0;
    private const double Gb = Mb * 1024.0;

    public static string Format(long bytes) => bytes switch
    {
        >= (long)Gb => $"{(bytes / Gb).ToString("F1", CultureInfo.InvariantCulture)} GB",
        >= (long)Mb => $"{(bytes / Mb).ToString("F0", CultureInfo.InvariantCulture)} MB",
        _ => $"{(bytes / Kb).ToString("F0", CultureInfo.InvariantCulture)} KB"
    };
}
