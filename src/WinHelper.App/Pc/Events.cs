using System.Diagnostics.Eventing.Reader;

namespace WinHelper.App.Pc;

internal sealed record PcEvent(DateTime When, int Id, string Source, string Text, IReadOnlyList<string> Values);

internal static class Events
{
    /// <summary>Newest events first. <paramref name="filter"/> is the inside of an XPath System[...] test.</summary>
    public static List<PcEvent> Read(string log, string filter, int days, int max)
    {
        var age = (long)TimeSpan.FromDays(days).TotalMilliseconds;
        var query = new EventLogQuery(log, PathType.LogName, $"*[System[({filter}) and TimeCreated[timediff(@SystemTime) <= {age}]]]")
        {
            ReverseDirection = true,
        };
        var found = new List<PcEvent>();
        using var reader = new EventLogReader(query);
        while (found.Count < max && reader.ReadEvent() is { } e)
        {
            using (e)
            {
                var values = e.Properties.Select(p => p.Value?.ToString() ?? "").ToList();
                string? text = null;
                try { text = e.FormatDescription(); }
                catch (EventLogException) { }
                found.Add(new PcEvent(e.TimeCreated ?? default, e.Id, e.ProviderName ?? "", OneLine(text ?? string.Join(" | ", values)), values));
            }
        }
        return found;
    }

    public static string From(string provider, params int[] ids) =>
        $"Provider[@Name='{provider}']" + (ids.Length == 0 ? "" : $" and ({string.Join(" or ", ids.Select(i => $"EventID={i}"))})");

    public static string Format(IEnumerable<PcEvent> events) =>
        Sections.Lines(events.Select(e => $"{e.When:yyyy-MM-dd HH:mm} [{e.Source} {e.Id}] {e.Text}"));

    private static string OneLine(string text)
    {
        text = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= 260 ? text : text[..260] + "...";
    }
}
