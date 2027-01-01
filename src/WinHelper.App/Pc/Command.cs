using System.Diagnostics;
using System.IO;
using System.Text;

namespace WinHelper.App.Pc;

internal sealed record CommandResult(int ExitCode, string Output);

/// <summary>Runs one of Windows' own tools from System32. Arguments are always constants in this app, never text from the AI.</summary>
internal static class Command
{
    public static async Task<CommandResult> RunAsync(string tool, string arguments, Action<string>? onLine = null, Encoding? encoding = null, CancellationToken ct = default)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, tool), arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (encoding is not null) start.StandardOutputEncoding = encoding;
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{tool} did not start.");
        var errors = process.StandardError.ReadToEndAsync(ct);
        var output = new StringBuilder();
        while (await process.StandardOutput.ReadLineAsync(ct) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            output.AppendLine(line.Trim());
            onLine?.Invoke(line);
        }
        output.Append(await errors);
        await process.WaitForExitAsync(ct);
        return new CommandResult(process.ExitCode, output.ToString().Trim());
    }
}
