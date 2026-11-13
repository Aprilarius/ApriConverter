using System.Text.Json;

namespace Apriconverter.Core;

public sealed record SavedQueueItem(string SourcePath, string? ResultPath, EncodeOptions? ResultOptions, EncodeOptions? Profile);
public sealed record SavedQueue(int Schema, EncodeOptions Defaults, int ParallelJobs, IReadOnlyList<SavedQueueItem> Files);

/// <summary>Atomic snapshots. An incomplete job always restarts from its source, never from a partial output.</summary>
public sealed class QueueStore(string path)
{
    private static bool HasAudioRuleFields(EncodeOptions? options) => options != null && (options.AudioLanguages != null || options.AudioPrimaryLanguage != null || options.PrimaryAudioTrack != null || options.AudioSourceIdentity != null);
    public SavedQueue? Load()
    {
        try {
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var state = JsonSerializer.Deserialize<SavedQueue>(stream);
            if (state?.Files?.Any(row => HasAudioRuleFields(row?.Profile) && !EncodeRules.AreValidOptions(row?.Profile)
                || HasAudioRuleFields(row?.ResultOptions) && !EncodeRules.AreValidOptions(row?.ResultOptions)) == true) return null;
            return state is { Schema: 1, Files: not null } && EncodeRules.AreValidOptions(state.Defaults)
                ? state with { ParallelJobs = Math.Clamp(state.ParallelJobs, 1, 4), Files = state.Files
                    .Where(row => row != null && !string.IsNullOrWhiteSpace(row.SourcePath) && Path.IsPathFullyQualified(row.SourcePath) && MediaEngine.IsSafeMediaPath(row.SourcePath))
                    .Take(1000).Select(row => row with {
                        Profile = EncodeRules.AreValidOptions(row.Profile) ? row.Profile : null,
                        ResultOptions = EncodeRules.AreValidOptions(row.ResultOptions) ? row.ResultOptions : null
                    }).ToArray() } : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
    public void Save(SavedQueue queue)
    {
        if (File.Exists(path) && Load() == null)
            throw new IOException("Существующая очередь повреждена или имеет неизвестную версию. Она сохранена без изменений; восстановите её либо переместите в резервную копию перед сохранением новой очереди.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.WriteAllText(temporary, JsonSerializer.Serialize(queue, new JsonSerializerOptions { WriteIndented = true }));
            for (var attempt = 0; attempt < 5; attempt++) {
                try { File.Move(temporary, path, true); break; }
                catch (IOException) when (attempt < 4) { Thread.Sleep(30); }
            }
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public static SavedQueue? ReadNexa(string path, string outputFolder)
    {
        try {
            using var json = JsonDocument.Parse(File.ReadAllText(path)); var root = json.RootElement;
            if (!root.TryGetProperty("Files", out var files)) return null;
            var entries = new List<SavedQueueItem>();
            foreach (var file in files.EnumerateArray()) {
                var source = file.GetProperty("SourcePath").GetString();
                if (source == null || !MediaEngine.IsSafeMediaPath(source)) continue;
                var result = file.TryGetProperty("CompletedOutputPath", out var completed) ? completed.GetString() : null;
                entries.Add(new(source, result, null, null));
            }
            return new(1, new(outputFolder), 1, entries);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }
}
