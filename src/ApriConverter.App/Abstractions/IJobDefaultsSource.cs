using ApriConverter.Core.Models;

namespace ApriConverter.App.Abstractions;

/// <summary>What a QueueViewModel needs to build a new job's EncodingSettings and know where to
/// save it — implemented by OutputSettingsViewModel (Convert: one global user-chosen format for
/// every file) and CompressionSettingsViewModel (Compression: format derived per-file from each
/// file's own source, only bitrate is shared/user-chosen).</summary>
public interface IJobDefaultsSource
{
    string OutputFolder { get; }

    /// <summary>Called right after a file is probed — OutputSettingsViewModel uses this to
    /// update its live size-estimate (SourceDuration); CompressionSettingsViewModel does the
    /// same for its own estimate.</summary>
    void OnFileProbed(MediaFile mediaFile);

    /// <summary>Builds the EncodingSettings for this specific file. Called once when the file is
    /// added, and again right before the job starts running (QueueViewModel.RunJobAsync
    /// re-materializes format/bitrate from "live" settings in case they changed after the file
    /// was queued but before it started) — always passed that job's OWN MediaFile, so a
    /// per-file-derived implementation (Compression) never picks up a different file's format.</summary>
    EncodingSettings BuildEncodingSettings(MediaFile mediaFile);
}
