namespace Apriconverter.Core;

internal sealed class OwnedJobStage : IDisposable
{
    public string Root { get; }
    private readonly List<string> files = [];
    private readonly List<string> directories = [];
    public OwnedJobStage(string folder, long requiredBytes)
    {
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("Выберите абсолютный путь папки результата.");
        Directory.CreateDirectory(folder);
        var driveRoot = Path.GetPathRoot(folder);
        if (driveRoot != null && !driveRoot.StartsWith("\\\\", StringComparison.Ordinal)) {
            var drive = new DriveInfo(driveRoot);
            if (drive.IsReady && drive.AvailableFreeSpace < requiredBytes + Math.Max(16 * 1024 * 1024L, requiredBytes / 100)) throw new IOException("Недостаточно места для нового файла и безопасного запаса. Исходник не перезаписывается.");
        }
        Root = Path.Combine(folder, ".apri-job-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Root);
    }
    public string File(string relative)
    {
        var path = Path.GetFullPath(Path.Combine(Root, relative));
        if (!path.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Некорректный путь временного файла.");
        if (!files.Contains(path)) files.Add(path);
        var parent = Path.GetDirectoryName(path)!;
        if (!string.Equals(parent, Root, StringComparison.OrdinalIgnoreCase)) {
            Directory.CreateDirectory(parent);
            var pending = new Stack<string>();
            for (var dir = parent; !string.IsNullOrEmpty(dir) && !string.Equals(dir, Root, StringComparison.OrdinalIgnoreCase); dir = Path.GetDirectoryName(dir)) {
                if (!directories.Contains(dir, StringComparer.OrdinalIgnoreCase)) pending.Push(dir);
            }
            while (pending.Count > 0) directories.Add(pending.Pop());
        }
        return path;
    }
    public static string Publish(string temporary, string folder, string sourceStem, string suffix, string extension, CancellationToken token)
    {
        for (var n = 1; ; n++) {
            token.ThrowIfCancellationRequested();
            var destination = OutputNames.Combine(folder, sourceStem, n == 1 ? suffix : suffix + "_" + n, extension);
            try { System.IO.File.Move(temporary, destination, false); return destination; }
            catch (IOException) when (System.IO.File.Exists(destination)) { }
        }
    }
    public void Dispose()
    {
        foreach(var file in files) try { if(System.IO.File.Exists(file)) System.IO.File.Delete(file); } catch(Exception error) when(error is IOException or UnauthorizedAccessException) { }
        foreach(var directory in directories.AsEnumerable().Reverse()) try { Directory.Delete(directory, false); } catch(Exception error) when(error is IOException or UnauthorizedAccessException) { }
        try { Directory.Delete(Root, false); } catch(Exception error) when(error is IOException or UnauthorizedAccessException) { }
    }
}
