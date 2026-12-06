using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Apriconverter.Core;

/// <summary>One writer per user and data directory. A failed handoff never starts another UI.</summary>
public sealed class SingleInstance : IDisposable
{
    private const int MaximumBytes = 1_048_576;
    private readonly Mutex gate;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ConcurrentQueue<string[]> requests = new();
    private readonly Task listener;
    private long requestVersion;
    private int disposed;
    public bool IsPrimary { get; }
    public string PipeName { get; }
    public long RequestVersion => Interlocked.Read(ref requestVersion);

    public SingleInstance(string dataDirectory)
    {
        var identity = Environment.UserDomainName + "\\" + Environment.UserName + "\n"
            + Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory)).ToUpperInvariant();
        PipeName = "ApriConverter.Activation." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        // Keep the handle alive instead of owning a thread-affine mutex across async operations.
        gate = new Mutex(false, (OperatingSystem.IsWindows() ? "Global\\" : "") + PipeName, out var created);
        IsPrimary = created;
        listener = IsPrimary ? Task.Run(ListenAsync) : Task.CompletedTask;
    }

    public bool TryDequeue(out string[] paths) => requests.TryDequeue(out paths!);

    public async Task<bool> ForwardAsync(string[] paths, Action<int>? grantForeground = null, CancellationToken token = default)
    {
        if (IsPrimary || !ValidPaths(paths)) return false;
        var payload = JsonSerializer.SerializeToUtf8Bytes(paths);
        if (payload.Length > MaximumBytes) return false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await client.ConnectAsync(timeout.Token).ConfigureAwait(false);
            var serverIdentity = new byte[4];
            await client.ReadExactlyAsync(serverIdentity, timeout.Token).ConfigureAwait(false);
            var processId = BinaryPrimitives.ReadInt32LittleEndian(serverIdentity);
            if (processId <= 0) return false;
            grantForeground?.Invoke(processId);
            var header = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
            await client.WriteAsync(header, timeout.Token).ConfigureAwait(false);
            await client.WriteAsync(payload, timeout.Token).ConfigureAwait(false);
            await client.FlushAsync(timeout.Token).ConfigureAwait(false);
            var response = new byte[1];
            await client.ReadExactlyAsync(response, timeout.Token).ConfigureAwait(false);
            return response[0] == 1;
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException) { return false; }
    }

    private async Task ListenAsync()
    {
        while (!lifetime.IsCancellationRequested) {
            try {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(lifetime.Token).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                var serverIdentity = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(serverIdentity, Environment.ProcessId);
                await pipe.WriteAsync(serverIdentity, timeout.Token).ConfigureAwait(false);
                await pipe.FlushAsync(timeout.Token).ConfigureAwait(false);
                var header = new byte[4];
                await pipe.ReadExactlyAsync(header, timeout.Token).ConfigureAwait(false);
                var length = BinaryPrimitives.ReadInt32LittleEndian(header);
                if (length is <= 0 or > MaximumBytes) continue;
                var payload = new byte[length];
                await pipe.ReadExactlyAsync(payload, timeout.Token).ConfigureAwait(false);
                var paths = JsonSerializer.Deserialize<string[]>(payload);
                if (paths == null || !ValidPaths(paths) || requests.Count >= 64) continue;
                requests.Enqueue(paths);
                Interlocked.Increment(ref requestVersion);
                await pipe.WriteAsync(new byte[] { 1 }, timeout.Token).ConfigureAwait(false);
                await pipe.FlushAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or JsonException or OperationCanceledException or UnauthorizedAccessException) {
                if (!lifetime.IsCancellationRequested) await Task.Delay(25, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static bool ValidPaths(string[] paths) => paths.Length <= 1000
        && paths.All(path => !string.IsNullOrWhiteSpace(path) && path.Length <= 32767 && Path.IsPathFullyQualified(path));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        try {
            lifetime.Cancel();
            listener.GetAwaiter().GetResult();
        }
        finally {
            lifetime.Dispose();
            gate.Dispose();
        }
    }
}

public static class LaunchArguments
{
    public static string[] Paths(string[] args, string workingDirectory)
    {
        var paths = new List<string>();
        foreach (var argument in args) {
            if (argument == "--import") continue;
            if (argument.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Неизвестный параметр запуска: " + argument);
            paths.Add(Path.GetFullPath(argument, workingDirectory));
            if (paths.Count > 1000) throw new ArgumentException("За один запуск можно передать не более 1000 путей.");
        }
        return paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
