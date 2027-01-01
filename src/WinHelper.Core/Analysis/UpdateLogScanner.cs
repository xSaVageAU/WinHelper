using System.Text;
using System.Text.RegularExpressions;

namespace WinHelper.Core.Analysis;

/// <summary>
/// Pulls the useful lines out of Windows' servicing logs. CBS.log can be hundreds of megabytes, so this reads
/// a line at a time and only keeps a short summary.
/// </summary>
public sealed partial class UpdateLogScanner
{
    private const int KeepErrors = 18;
    private const int MaxLine = 240;

    private static readonly (string Needle, string Meaning)[] Signs =
    [
        ("SpaceCheck: Insufficient free space", "The hidden EFI boot partition did not have enough free space for the update"),
        ("ServicingBootFiles failed", "Windows could not write its new startup files to the EFI boot partition"),
        ("ERROR_SXS_COMPONENT_STORE_CORRUPT", "The component store (Windows' own copy of its system files) is damaged"),
        ("CBS_E_STORE_CORRUPTION", "The component store is damaged"),
        ("ERROR_SXS_ASSEMBLY_MISSING", "A system component is missing from the component store"),
        ("CBS_E_SOURCE_MISSING", "Files needed to repair or update Windows are missing"),
        ("ERROR_DISK_FULL", "Ran out of disk space"),
        ("ERROR_SHARING_VIOLATION", "Another program was holding a file the update needed"),
        ("CBS_E_INSTALLERS_FAILED", "One of the final install steps failed"),
        ("Startup: Changes will be rolled back", "The update failed during restart and was undone"),
        ("Startup: Rolling back", "The update failed during restart and was undone"),
    ];

    /// <summary>Lines that look like failures but appear on healthy PCs all the time.</summary>
    private static readonly string[] Noise =
    [
        "ERROR_NO_IMPERSONATION_TOKEN", "CBS_E_INVALID_PACKAGE", "0x800f0805", "CBS_E_NOT_APPLICABLE", "0x800f081e",
        "CurrentBuildNumber from the registry", "Failed compressing file",
    ];

    private readonly Dictionary<string, (int Count, string First, string Last, string Example)> _signs = [];
    private readonly LinkedList<string> _errors = [];
    private readonly Dictionary<string, LinkedListNode<string>> _seen = [];

    public void Scan(TextReader reader, CancellationToken ct = default)
    {
        var read = 0;
        while (reader.ReadLine() is { } line)
        {
            if (++read % 5000 == 0) ct.ThrowIfCancellationRequested();
            var matched = false;
            foreach (var (needle, meaning) in Signs)
            {
                if (!line.Contains(needle, StringComparison.OrdinalIgnoreCase)) continue;
                var time = TimeOf(line);
                _signs[meaning] = _signs.TryGetValue(meaning, out var old)
                    ? old with { Count = old.Count + 1, Last = time }
                    : (1, time, time, Shorten(line));
                matched = true;
            }
            if (matched || LooksLikeError(line)) KeepError(line);
        }
    }

    public string Summarise()
    {
        var output = new StringBuilder();
        if (_signs.Count == 0) output.AppendLine("No well-known failure signs were found.");
        foreach (var (meaning, s) in _signs.OrderByDescending(s => s.Value.Last, StringComparer.Ordinal))
            output.AppendLine($"- {meaning}: seen {s.Count}x, first {s.First}, last {s.Last}. Example: {s.Example}");

        if (_errors.Count > 0)
        {
            output.AppendLine().AppendLine("Latest error lines (repeats removed):");
            foreach (var line in _errors) output.AppendLine(Shorten(line));
        }
        return output.ToString();
    }

    private static bool LooksLikeError(string line) =>
        (line.Contains(", Error ", StringComparison.Ordinal) ||
            (line.Contains("fail", StringComparison.OrdinalIgnoreCase) && FailureCode().IsMatch(line))) &&
        !Noise.Any(n => line.Contains(n, StringComparison.OrdinalIgnoreCase));

    private void KeepError(string line)
    {
        var key = Numbers().Replace(WithoutTime(line), "#");
        if (_seen.Remove(key, out var old)) _errors.Remove(old);
        _seen[key] = _errors.AddLast(line);
        if (_errors.Count <= KeepErrors) return;
        var dropped = _errors.First!;
        _errors.RemoveFirst();
        _seen.Remove(Numbers().Replace(WithoutTime(dropped.Value), "#"));
    }

    private static string TimeOf(string line) => Time().Match(line) is { Success: true } m ? m.Value : "unknown time";
    private static string WithoutTime(string line) => Time().Replace(line, "", 1);

    private static string Shorten(string line)
    {
        line = Spaces().Replace(line, " ").Trim();
        return line.Length <= MaxLine ? line : line[..MaxLine] + "...";
    }

    [GeneratedRegex(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d")]
    private static partial Regex Time();

    [GeneratedRegex(@"0x(8|c)[0-9a-f]{7}", RegexOptions.IgnoreCase)]
    private static partial Regex FailureCode();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Numbers();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();
}
