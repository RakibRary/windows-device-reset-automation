using System.Diagnostics;

namespace BreakFix.Core.Infrastructure;

/// <summary>Runs a console tool hidden, captures its output, and never hangs past a timeout.</summary>
internal static class ProcessRunner
{
    public sealed record Output(int ExitCode, string StdOut, string StdErr, bool TimedOut)
    {
        public string Combined => (StdOut + "\n" + StdErr).Trim();
        public bool Succeeded => !TimedOut && ExitCode == 0;
    }

    public static Output Run(string fileName, string arguments, int timeoutMs = 30_000)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // Closed stdin: tools like "net use" fail fast instead of waiting for a typed password.
            RedirectStandardInput = true,
            CreateNoWindow = true
        };

        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"{fileName} could not be started.");
        p.StandardInput.Close();

        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();

        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(true); } catch { /* best effort */ }
            return new Output(-1, SafeResult(stdout), SafeResult(stderr), TimedOut: true);
        }

        p.WaitForExit(); // flush async readers
        return new Output(p.ExitCode, stdout.Result, stderr.Result, TimedOut: false);
    }

    private static string SafeResult(Task<string> t) =>
        t.Wait(1000) ? t.Result : "";
}
