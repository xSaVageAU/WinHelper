using System.Text;

namespace WinHelper.App.Pc;

/// <summary>Builds a check's output from parts, so one unreadable part doesn't lose the rest.</summary>
internal sealed class Sections(CancellationToken ct)
{
    private readonly StringBuilder _text = new();

    public Sections Add(string title, Func<string> read)
    {
        ct.ThrowIfCancellationRequested();
        string body;
        try { body = read().Trim(); }
        catch (Exception e) when (e is not OperationCanceledException) { body = $"(could not be read: {e.Message.Trim()})"; }
        _text.AppendLine($"## {title}").AppendLine(body.Length == 0 ? "none" : body).AppendLine();
        return this;
    }

    public override string ToString() => _text.ToString().TrimEnd();

    public static string Lines(IEnumerable<string> items) => string.Join("\n", items.Select(i => "- " + i));
}
