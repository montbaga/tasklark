using System.Diagnostics;

namespace Tasklark.Body;

/// <summary>Small programs that every Ubuntu has, for what has no other door.</summary>
public static class Run
{
    /// <summary>What it wrote, and how it ended; null when it isn't there or took too long.</summary>
    public static (int Code, string Text, string Problem)? Read(string program, IEnumerable<string> arguments, int ms = 5000, string? input = null)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = input is not null, UseShellExecute = false });
            if (process is null) return null;
            var (text, problem) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
            if (input is not null) { process.StandardInput.Write(input); process.StandardInput.Close(); }
            if (!process.WaitForExit(ms) || !Task.WhenAll(text, problem).Wait(1000)) { process.Kill(true); return null; }
            return (process.ExitCode, text.Result, problem.Result);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or AggregateException) { return null; }
    }

    public static bool Does(string program, params string[] arguments) => Read(program, arguments) is { Code: 0 };

    public static bool Has(string program) => (Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin").Split(':', StringSplitOptions.RemoveEmptyEntries).Append("/snap/bin").Any(f => File.Exists(Path.Combine(f, program)));

    /// <summary>A setting of the desktop, as text without its quotes; null when this desktop has no such one.</summary>
    public static string? Setting(string schema, string key) => Read("gsettings", ["get", schema, key]) is { Code: 0 } got ? got.Text.Trim().Trim('\'') : null;
    public static bool Set(string schema, string key, string value) => Does("gsettings", "set", schema, key, value);
}
