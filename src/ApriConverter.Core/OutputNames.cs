namespace Apriconverter.Core;

/// <summary>Reserve space for the complete suffix and extension within an NTFS filename component.</summary>
public static class OutputNames
{
    public static string Combine(string folder, string baseName, string suffix, string extension)
    {
        var available = 255 - suffix.Length - extension.Length;
        if (available < 1) throw new ArgumentException("Слишком длинный суффикс результата.", nameof(suffix));
        var length = Math.Min(baseName.Length, available);
        // UTF-16 filenames must never end with half a supplementary Unicode character.
        if (length > 0 && char.IsHighSurrogate(baseName[length - 1])) length--;
        return Path.Combine(folder, baseName[..length] + suffix + extension);
    }
}
