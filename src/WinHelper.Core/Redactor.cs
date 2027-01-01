using System.Text.RegularExpressions;

namespace WinHelper.Core;

/// <summary>Removes details that identify the person before text goes to the AI or into a report.</summary>
public sealed partial class Redactor
{
    private readonly List<(Regex Pattern, string Replacement)> _names = [];

    public Redactor(string? userName = null, string? computerName = null)
    {
        AddName(computerName, "[pc-name]");
        AddName(userName, "[user]");
    }

    private void AddName(string? name, string replacement)
    {
        // Very short names would also match ordinary words and wreck the logs.
        if (string.IsNullOrWhiteSpace(name) || name.Length < 3) return;
        _names.Add((new Regex($@"(?<![A-Za-z0-9]){Regex.Escape(name)}(?![A-Za-z0-9])", RegexOptions.IgnoreCase), replacement));
    }

    public string Clean(string text)
    {
        text = UserFolder().Replace(text, "$1[user]");
        text = Email().Replace(text, "[email]");
        text = Sid().Replace(text, "[account-id]");
        text = Mac().Replace(text, "[network-id]");
        text = ProductKey().Replace(text, "[product-key]");
        foreach (var (pattern, replacement) in _names) text = pattern.Replace(text, replacement);
        return text;
    }

    [GeneratedRegex(@"(\\Users\\)(?!Public\b|Default\b|All Users\b|\[user\])[^\\/:*?""<>|\r\n]+", RegexOptions.IgnoreCase)]
    private static partial Regex UserFolder();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    [GeneratedRegex(@"S-1-5-21-\d+-\d+-\d+(-\d+)?")]
    private static partial Regex Sid();

    [GeneratedRegex(@"\b([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b")]
    private static partial Regex Mac();

    [GeneratedRegex(@"\b([A-Z0-9]{5}-){4}[A-Z0-9]{5}\b")]
    private static partial Regex ProductKey();
}
