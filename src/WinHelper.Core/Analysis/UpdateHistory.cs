using System.Text;
using System.Text.RegularExpressions;

namespace WinHelper.Core.Analysis;

public sealed record UpdateAttempt(DateTime WhenUtc, string Title, bool Succeeded, int HResult, bool IsUninstall = false);

/// <summary>Turns a flat update history into what matters: which update keeps failing, how often and why.</summary>
public static partial class UpdateHistory
{
    public static string Summarise(IReadOnlyCollection<UpdateAttempt> attempts)
    {
        if (attempts.Count == 0) return "No update history was found.";

        // Defender definitions install daily and would bury everything else.
        var real = attempts.Where(a => !a.IsUninstall && !IsDefinition(a.Title)).OrderByDescending(a => a.WhenUtc).ToList();
        var output = new StringBuilder();

        var failing = real.GroupBy(a => KeyFor(a.Title)).Where(g => g.Any(a => !a.Succeeded)).ToList();
        if (failing.Count == 0) output.AppendLine("No failed updates in the history (other than any Defender definitions).");
        foreach (var group in failing)
        {
            var failures = group.Where(a => !a.Succeeded).ToList();
            var codes = string.Join("; ", failures.Select(f => UpdateErrorCodes.Describe(f.HResult)).Distinct());
            var outcome = group.First().Succeeded ? "the latest try SUCCEEDED" : "STILL FAILING on the latest try";
            output.AppendLine($"- {group.First().Title}: failed {failures.Count}x between {failures[^1].WhenUtc:yyyy-MM-dd} and {failures[0].WhenUtc:yyyy-MM-dd}, {outcome}. Errors: {codes}");
        }

        output.AppendLine().AppendLine("Most recent updates (newest first, UTC):");
        foreach (var a in real.Take(15))
            output.AppendLine($"- {a.WhenUtc:yyyy-MM-dd HH:mm} {(a.Succeeded ? "ok" : "FAILED " + UpdateErrorCodes.Describe(a.HResult))}: {a.Title}");
        return output.ToString();
    }

    private static bool IsDefinition(string title) => title.Contains("KB2267602", StringComparison.OrdinalIgnoreCase);

    private static string KeyFor(string title) => Kb().Match(title) is { Success: true } m ? m.Value.ToUpperInvariant() : title;

    [GeneratedRegex(@"KB\d{6,8}", RegexOptions.IgnoreCase)]
    private static partial Regex Kb();
}
