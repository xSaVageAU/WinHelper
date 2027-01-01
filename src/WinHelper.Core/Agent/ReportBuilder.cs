using System.Text;

namespace WinHelper.Core.Agent;

/// <summary>Writes the report for the helper: the story first, then the technical details.</summary>
public static class ReportBuilder
{
    public static string Build(HelperSession session, DateTime now)
    {
        var log = session.Log;
        var text = new StringBuilder();
        text.AppendLine($"WinHelper report, {now:yyyy-MM-dd HH:mm}");
        text.AppendLine("Names, emails and account IDs were removed where the app could spot them.");

        Heading(text, "WHAT HAPPENED");
        var story = log.Where(e => e.Kind != EntryKind.Check).ToList();
        if (story.Count == 0) text.AppendLine("The report was made without describing a problem.");
        foreach (var e in story)
        {
            text.AppendLine($"[{e.When:HH:mm}] {Label(e.Kind)}{e.Title}");
            text.AppendLine(Indent(e.Text)).AppendLine();
        }

        if (session.Earlier.Count > 0)
        {
            Heading(text, "EARLIER TIMES THE APP WAS USED");
            foreach (var line in session.Earlier) text.AppendLine(line);
        }

        Heading(text, "TECHNICAL DETAILS");
        foreach (var e in log.Where(e => e.Kind == EntryKind.Check))
        {
            text.AppendLine($"--- {e.Title} ({e.When:HH:mm}) ---");
            text.AppendLine(e.Text.TrimEnd()).AppendLine();
        }
        if (session.Cost > 0) text.AppendLine(FormattableString.Invariant($"AI cost for this session: ${session.Cost:0.0000}"));
        return text.ToString();
    }

    private static string Label(EntryKind kind) => kind switch
    {
        EntryKind.Question => "Asked: ",
        EntryKind.Answer => "App's answer: ",
        EntryKind.Fix => "Fix. ",
        _ => "",
    };

    private static void Heading(StringBuilder text, string title) =>
        text.AppendLine().AppendLine(new string('=', 60)).AppendLine(title).AppendLine(new string('=', 60));

    private static string Indent(string text) => "  " + text.Trim().ReplaceLineEndings(Environment.NewLine + "  ");
}
