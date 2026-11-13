using System.Text.Json;
using System.Security;

namespace Apriconverter.Core.Processing;

public sealed record RecoverableConversion(
    string SessionPath,
    string SourceName,
    string OutputPath,
    DateTime StartedUtc);

public sealed class PartialRecoveryService(ProcessingContext context)
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly string sessionsFolder = Path.Combine(context.DataDirectory, "Recovery");

    public void Begin(string sourceName, string outputPath)
    {
        try
        {
            Directory.CreateDirectory(sessionsFolder);
            var session = new RecoveryData(Path.GetFileName(sourceName), Path.GetFullPath(outputPath), DateTime.UtcNow);
            var sessionPath = SessionPathFor(outputPath);
            var temporaryPath = sessionPath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(session, SerializerOptions));
            File.Move(temporaryPath, sessionPath, overwrite: true);
        }
        catch (Exception exception) when (IsExpectedFileException(exception))
        {
            // Recovery metadata must not block conversion.
        }
    }

    public void Complete(string outputPath)
    {
        try
        {
            var sessionPath = SessionPathFor(outputPath);
            if (File.Exists(sessionPath))
            {
                File.Delete(sessionPath);
            }
        }
        catch (Exception exception) when (IsExpectedFileException(exception))
        {
            // A stale marker is harmless and is pruned on the next startup.
        }
    }

    public IReadOnlyList<RecoverableConversion> FindRecoverable()
    {
        var results = new List<RecoverableConversion>();
        try
        {
            if (!Directory.Exists(sessionsFolder))
            {
                return results;
            }

            foreach (var sessionPath in Directory.EnumerateFiles(sessionsFolder, "*.json"))
            {
                try
                {
                    var data = JsonSerializer.Deserialize<RecoveryData>(File.ReadAllText(sessionPath));
                    if (data is null
                        || string.IsNullOrWhiteSpace(data.SourceName)
                        || !Path.IsPathFullyQualified(data.OutputPath)
                        || !string.Equals(
                            Path.GetFullPath(sessionPath),
                            Path.GetFullPath(SessionPathFor(data.OutputPath)),
                            StringComparison.OrdinalIgnoreCase)
                        || !File.Exists(data.OutputPath)
                        || new FileInfo(data.OutputPath).Length < 64 * 1024)
                    {
                        TryDelete(sessionPath);
                        continue;
                    }

                    results.Add(new RecoverableConversion(
                        sessionPath,
                        data.SourceName,
                        data.OutputPath,
                        data.StartedUtc));
                }
                catch (Exception exception) when (IsExpectedFileException(exception))
                {
                    TryDelete(sessionPath);
                }
            }
        }
        catch (Exception exception) when (IsExpectedFileException(exception))
        {
            // Startup continues if the recovery folder is inaccessible.
        }

        return results.OrderByDescending(item => item.StartedUtc).ToArray();
    }

    public bool TryDeleteOutput(RecoverableConversion session)
    {
        ArgumentNullException.ThrowIfNull(session);
        try
        {
            if (!string.Equals(
                    Path.GetFullPath(session.SessionPath),
                    Path.GetFullPath(SessionPathFor(session.OutputPath)),
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (File.Exists(session.OutputPath))
            {
                File.Delete(session.OutputPath);
            }
            Resolve(session);
            return true;
        }
        catch (Exception exception) when (IsExpectedFileException(exception))
        {
            return false;
        }
    }

    public static void Resolve(RecoverableConversion session)
    {
        ArgumentNullException.ThrowIfNull(session);
        try
        {
            if (File.Exists(session.SessionPath))
            {
                File.Delete(session.SessionPath);
            }
        }
        catch (Exception exception) when (IsExpectedFileException(exception))
        {
            // The same session can be offered again if marker cleanup is blocked.
        }
    }

    private string SessionPathFor(string outputPath)
    {
        var normalized = Path.GetFullPath(outputPath).ToUpperInvariant();
        var hash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(normalized)));
        return Path.Combine(sessionsFolder, $"{hash}.json");
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (IsExpectedFileException(exception))
        {
            // Stale recovery metadata can be pruned on a later startup.
        }
    }

    private static bool IsExpectedFileException(Exception exception) =>
        exception is IOException
            or UnauthorizedAccessException
            or SecurityException
            or JsonException
            or ArgumentException
            or NotSupportedException;

    private sealed record RecoveryData(string SourceName, string OutputPath, DateTime StartedUtc);
}
