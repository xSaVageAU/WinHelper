namespace WinHelper.Core.Agent;

public sealed record Question(string Text, IReadOnlyList<string> Options);

/// <summary>A big button on the first screen, and the plain questions that follow it.</summary>
public sealed record ProblemKind(string Label, string Icon, IReadOnlyList<Question> Questions);

public static class Intake
{
    private static readonly Question Since = new("When did it start?",
        ["Today", "In the last week", "A few weeks ago", "Longer than that", "Not sure"]);

    // Icons are Segoe MDL2 Assets glyphs, which Windows 10 and 11 both include.
    public static IReadOnlyList<ProblemKind> Kinds { get; } =
    [
        new("Windows updates", "\uE895",
        [
            new("What does the update do?",
                ["Gets stuck on a percentage", "Fails and undoes itself", "Keeps coming back again and again", "Takes forever but finishes", "Not sure"]),
            new("Have you had to turn the PC off while it was updating?", ["Yes", "No", "Not sure"]),
            Since,
        ]),
        new("It's slow", "\uE916",
        [
            new("When is it slow?", ["All the time", "Just after turning it on", "In games", "Only in one program", "It comes and goes"]),
            Since,
        ]),
        new("Crashes or restarts", "\uE7BA",
        [
            new("What happens?", ["Blue screen", "Turns off or restarts by itself", "Everything freezes", "One game or program closes", "The screen goes black"]),
            new("How often?", ["Just once", "Now and then", "Every day", "Many times a day"]),
            Since,
        ]),
        new("No sound", "\uE74F",
        [
            new("What's missing?", ["No sound at all", "No sound in one program", "My microphone", "Sound crackles or cuts out"]),
            Since,
        ]),
        new("Internet trouble", "\uE774",
        [
            new("What's it doing?", ["Nothing loads", "It's slow", "It keeps dropping out", "One site or game won't connect"]),
            new("Do other devices, like your phone, work on the same internet?", ["Yes, they're fine", "No, they're bad too", "Not sure"]),
            Since,
        ]),
        new("A strange message", "\uE8BD",
        [
            new("Where did it show up?", ["In the corner of the screen", "In the middle of the screen", "In my web browser", "While the PC was starting"]),
            Since,
        ]),
    ];

    public static string Describe(ProblemKind? kind, IEnumerable<(string Question, string Answer)> answers, string ownWords)
    {
        var lines = new List<string>();
        if (kind is not null) lines.Add($"Problem: {kind.Label}");
        lines.AddRange(answers.Select(a => $"{a.Question} {a.Answer}"));
        if (!string.IsNullOrWhiteSpace(ownWords)) lines.Add($"In their own words: {ownWords.Trim()}");
        return string.Join("\n", lines);
    }
}
