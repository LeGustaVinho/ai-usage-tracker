using System.Diagnostics;
using System.IO;
using System.Text;

namespace AIUsageTracker.Services;

internal static class CliProcess
{
    internal static string? FindClaude() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"))
            .Where(Path.IsPathFullyQualified).Select(dir => Path.Combine(dir, "claude.exe")).FirstOrDefault(File.Exists);

    internal static ProcessStartInfo CreateStartInfo(string path, params string[] arguments)
    {
        var info = new ProcessStartInfo
        {
            FileName = path,
            StandardOutputEncoding = Encoding.UTF8,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        // The CLI only needs account data. Avoid project-level hooks and Git discovery.
        string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AIUsageTracker");
        if (Directory.Exists(appData) && Path.IsPathFullyQualified(path))
            info.WorkingDirectory = appData;
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);

        return info;
    }

    internal static Task<string?> ReadAsync(string path, string[] arguments, CancellationToken token) =>
        RunAsync(CreateStartInfo(path, arguments), TimeSpan.FromSeconds(8), token);

    internal static async Task<string?> RunAsync(ProcessStartInfo info, TimeSpan timeLimit,
        CancellationToken cancellationToken, bool keepInputOpen = false, bool acceptExitOne = false,
        Func<StreamReader, StreamWriter, CancellationToken, Task<string?>>? exchange = null)
    {
        using var process = new Process { StartInfo = info };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeLimit);
        var token = timeout.Token;
        try
        {
            token.ThrowIfCancellationRequested();
            if (!process.Start()) return null;
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            string? output;
            if (exchange != null)
            {
                output = await exchange(process.StandardOutput, process.StandardInput, token);
            }
            else
            {
                if (!keepInputOpen) process.StandardInput.Close();
                output = await process.StandardOutput.ReadToEndAsync(token);
            }
            await Task.WhenAll(stderr, process.WaitForExitAsync(token));
            return process.ExitCode == 0 || (acceptExitOne && process.ExitCode == 1) ? output : null;
        }
        catch (OperationCanceledException)
        {
            KillIfRunning();
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            KillIfRunning();
            Debug.WriteLine($"CLI failed: {ex.Message}");
            return null;
        }

        void KillIfRunning()
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }
}
