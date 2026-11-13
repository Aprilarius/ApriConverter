using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using Apriconverter.Core;

internal static class SingleInstanceChecks
{
    public static void Run(Action<string, Action> test, string root)
    {
        static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
        int Child(string scope, params string[] paths) {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
            start.ArgumentList.Add("--activation-client"); start.ArgumentList.Add(scope);
            foreach (var path in paths) start.ArgumentList.Add(path);
            using var process = Process.Start(start)!;
            if (!process.WaitForExit(10000)) { process.Kill(true); process.WaitForExit(); throw new Exception("Child activation timed out"); }
            return process.ExitCode;
        }
        test("activation_cross_process_handoff_and_restart", () => {
            var scope = Path.Combine(root, "instance-" + Guid.NewGuid().ToString("N"));
            var paths = new[] { Path.Combine(root, "Тест & ; первый.mkv"), Path.Combine(root, "second.mp4") };
            using (var primary = new SingleInstance(scope)) {
                Require(primary.IsPrimary, "Initial process is not primary");
                Require(Child(scope, paths) == 0, "Second process became primary or failed handoff");
                Require(primary.TryDequeue(out var received) && received.SequenceEqual(paths), "Cross-process paths changed");
                Require(Child(scope) == 0 && primary.TryDequeue(out var empty) && empty.Length == 0, "Focus request lost");
            }
            Require(Child(scope) == 3, "Closed primary prevented restart");
        });
        test("activation_isolates_data_directories", () => {
            using var left = new SingleInstance(Path.Combine(root, "scope-left"));
            using var right = new SingleInstance(Path.Combine(root, "scope-right"));
            Require(left.IsPrimary && right.IsPrimary && left.PipeName != right.PipeName, "Independent data directories shared a writer lock");
            using var same = new SingleInstance(Path.Combine(root, "scope-left", "."));
            Require(!same.IsPrimary, "Equivalent paths bypassed the writer lock");
        });
        test("activation_concurrent_requests_are_not_lost", () => {
            var scope = Path.Combine(root, "concurrent-activation");
            using var primary = new SingleInstance(scope);
            using var client = new SingleInstance(scope);
            var tasks = Enumerable.Range(0, 8).Select(i => client.ForwardAsync([Path.Combine(root, i + ".mkv")])).ToArray();
            Require(Task.WhenAll(tasks).GetAwaiter().GetResult().All(x => x), "Concurrent request rejected");
            var received = new List<string>();
            while (primary.TryDequeue(out var paths)) received.AddRange(paths);
            Require(received.Distinct().Count() == 8, "Concurrent files lost or duplicated");
        });
        test("activation_rejects_invalid_frames_and_recovers", () => {
            using var primary = new SingleInstance(Path.Combine(root, "malformed-activation"));
            foreach (var bytes in new byte[][] { [255, 255, 255, 127], [1, 0, 0, 0, 123], [4, 0, 0, 0, 110, 117, 108, 108] }) {
                using var raw = new NamedPipeClientStream(".", primary.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                raw.Connect(5000); raw.ReadExactly(new byte[4]); raw.Write(bytes); raw.Flush();
                Require(raw.ReadByte() == -1, "Malformed frame acknowledged");
            }
            using var client = new SingleInstance(Path.Combine(root, "malformed-activation"));
            Require(!client.ForwardAsync(["relative.mkv"]).GetAwaiter().GetResult(), "Relative IPC path accepted");
            var serverProcessId = 0;
            Require(client.ForwardAsync([], id => serverProcessId = id).GetAwaiter().GetResult(), "Malformed client stopped server");
            Require(serverProcessId == Environment.ProcessId, "Foreground permission targeted another process");
            Require(primary.TryDequeue(out var paths) && paths.Length == 0 && !primary.TryDequeue(out _), "Malformed request reached queue");
        });
        test("activation_busy_queue_is_bounded", () => {
            var scope = Path.Combine(root, "bounded-activation");
            using var primary = new SingleInstance(scope); using var client = new SingleInstance(scope);
            for (var i = 0; i < 64; i++) Require(client.ForwardAsync([]).GetAwaiter().GetResult(), "Queue rejected request below capacity");
            Require(!client.ForwardAsync([]).GetAwaiter().GetResult(), "Queue exceeded capacity");
            Require(primary.TryDequeue(out _) && client.ForwardAsync([]).GetAwaiter().GetResult(), "Queue did not recover after draining");
        });
        test("activation_stalled_client_times_out_and_server_recovers", () => {
            var scope = Path.Combine(root, "stalled-activation");
            using var primary = new SingleInstance(scope);
            using (var stalled = new NamedPipeClientStream(".", primary.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly)) {
                stalled.Connect(5000);
                stalled.ReadExactly(new byte[4]);
                stalled.Write(new byte[] { 8, 0, 0, 0 }); stalled.Flush();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                Require(stalled.ReadAsync(new byte[1], timeout.Token).AsTask().GetAwaiter().GetResult() == 0, "Partial frame kept server blocked");
            }
            using var client = new SingleInstance(scope);
            Require(client.ForwardAsync([]).GetAwaiter().GetResult(), "Server did not recover after timeout");
        });
        test("activation_missing_server_fails_without_second_writer", () => {
            var scope = Path.Combine(root, "disconnected-activation");
            var primary = new SingleInstance(scope);
            using var client = new SingleInstance(scope);
            primary.Dispose();
            Require(!client.IsPrimary && !client.ForwardAsync([]).GetAwaiter().GetResult(), "Disconnected client became another writer");
        });
        test("launch_arguments_preserve_relative_unicode_and_multiple_paths", () => {
            var paths = LaunchArguments.Paths(["--import", "Тест & ; файл.mkv", "other.mp4", "other.mp4"], root);
            Require(paths.SequenceEqual(new[] { Path.Combine(root, "Тест & ; файл.mkv"), Path.Combine(root, "other.mp4") }), "Launch arguments corrupted or not resolved relative to sender");
            try { LaunchArguments.Paths(["--unknown"], root); throw new Exception("Unknown switch accepted"); }
            catch (ArgumentException) { }
        });
    }
}
