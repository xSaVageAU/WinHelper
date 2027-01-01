using System.Text.Json;
using System.Text.Json.Nodes;
using WinHelper.Core.Ai;

namespace WinHelper.Core.Agent;

public enum Confidence { Sure, Likely, Unsure }

public sealed record Answer(
    string Headline, string Explanation, Confidence Confidence, IReadOnlyList<string> Steps, IFix? Fix, bool NeedsHelper);

/// <summary>What the session needs from the screen.</summary>
public interface ISessionUi
{
    void ShowProgress(string text);
    Task<string> AskAsync(Question question, CancellationToken ct);
}

public enum EntryKind { Person, Question, Check, Answer, Fix, Problem }

public sealed record LogEntry(DateTime When, EntryKind Kind, string Title, string Text);

/// <summary>One conversation: runs the checks the AI asks for until it has an answer to show.</summary>
public sealed class HelperSession
{
    private const int MaxTurns = 14;
    private const int MaxCheckLength = 9000;

    private readonly IAiClient _ai;
    private readonly IReadOnlyList<ICheck> _checks;
    private readonly IReadOnlyList<IFix> _fixes;
    private readonly ISessionUi _ui;
    private readonly Redactor _redactor;
    private readonly JsonArray _messages;
    private readonly JsonArray _tools;
    private readonly History _history;
    private readonly List<LogEntry> _log = [];

    public HelperSession(IAiClient ai, IReadOnlyList<ICheck> checks, IReadOnlyList<IFix> fixes, ISessionUi ui, Redactor redactor, HelperConfig config, History history)
    {
        (_ai, _checks, _fixes, _ui, _redactor, _history) = (ai, checks, fixes, ui, redactor, history);
        Earlier = history.Read();
        _messages = [Message("system", Prompt.Build(config, fixes, Earlier, DateTime.Now))];
        _tools = ToolSchemas.Build(checks, fixes);
    }

    /// <summary>Everything that happened, already redacted, for the report.</summary>
    public IReadOnlyList<LogEntry> Log => _log;

    /// <summary>What happened the last few times the app was used.</summary>
    public IReadOnlyList<string> Earlier { get; }

    public double Cost { get; private set; }

    /// <summary>Tells the AI something new from the person, then works until there is an answer.</summary>
    public Task<Answer> SendAsync(string text, CancellationToken ct)
    {
        text = _redactor.Clean(text);
        Record(EntryKind.Person, "They said", text);
        _messages.Add(Message("user", text));
        return ResumeAsync(ct);
    }

    /// <summary>Records a fix that was run or undone, so the AI and the report both know.</summary>
    public void RecordFix(IFix fix, FixResult result, bool undone = false)
    {
        var what = undone ? "Undid" : "Ran";
        var text = _redactor.Clean($"{(result.Worked ? "Finished" : "Did not work")}: {result.Summary}\n{result.Details}".Trim());
        Record(EntryKind.Fix, $"{what}: {fix.Title}", text);
        _history.Add(DateTime.Now, $"{what} the fix {fix.Id}. {(result.Worked ? "It finished." : "It did not work.")}");
        _messages.Add(Message("user", $"[From the app] {what} the fix {fix.Id}. {Limit(text)}"));
    }

    public void RecordProblem(string text) => Record(EntryKind.Problem, "Problem with the app", _redactor.Clean(text));

    /// <summary>Carries on from where it stopped, e.g. after the connection dropped.</summary>
    public async Task<Answer> ResumeAsync(CancellationToken ct)
    {
        for (var turn = 1; turn <= MaxTurns; turn++)
        {
            if (turn == MaxTurns - 1)
                _messages.Add(Message("user", "[From the app] That's enough checking. Call show_answer now with what you have."));

            _ui.ShowProgress(turn == 1 ? "Thinking it through" : "Working out what it means");
            var reply = await _ai.CompleteAsync(_messages, _tools, ct);
            Cost += reply.Cost;

            var calls = (reply.Message["tool_calls"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
            if (calls.Count == 0)
            {
                var text = reply.Message["content"]?.ToString().Trim() ?? "";
                if (text.Length == 0) continue;
                _messages.Add(reply.Message);
                return Show(new Answer("Here's what I found", text, Confidence.Unsure, [], null, false));
            }

            // Every call needs a result before the next request, so they are added together at the end.
            // If anything is cancelled part-way, the conversation stays valid and can be resumed.
            Answer? answer = null;
            var results = new List<JsonObject>();
            foreach (var call in calls)
            {
                var (result, shown) = await HandleAsync(call, ct);
                answer ??= shown;
                results.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = call["id"]?.ToString(), ["content"] = result });
            }
            _messages.Add(reply.Message);
            foreach (var result in results) _messages.Add(result);
            if (answer is not null) return Show(answer);
        }

        return Show(new Answer("I couldn't work this one out",
            "I checked the PC but couldn't find a clear cause. Make a report and someone can look at the details.",
            Confidence.Unsure, [], null, true));
    }

    /// <summary>Runs every check that hasn't been run yet. Needs no AI, so a report works offline.</summary>
    public async Task RunRemainingChecksAsync(CancellationToken ct)
    {
        foreach (var check in _checks.Where(c => !_log.Any(e => e.Kind == EntryKind.Check && e.Title == c.Id)))
            await RunCheckAsync(check, ct);
    }

    private async Task<(string Result, Answer? Answer)> HandleAsync(JsonObject call, CancellationToken ct)
    {
        var name = call["function"]?["name"]?.ToString() ?? "";
        JsonObject args;
        try
        {
            var raw = call["function"]?["arguments"]?.ToString();
            args = string.IsNullOrWhiteSpace(raw) ? [] : JsonNode.Parse(raw) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            return ("Error: the arguments were not valid JSON. Try again.", null);
        }

        switch (name)
        {
            case ToolSchemas.AskUser:
                var question = Text(args, "question");
                if (question.Length == 0) return ("Error: question is required.", null);
                var reply = _redactor.Clean(await _ui.AskAsync(new Question(question, Strings(args, "options")), ct));
                Record(EntryKind.Question, question, reply);
                return (reply, null);

            case ToolSchemas.ShowAnswer:
                return await ReadAnswerAsync(args, ct);

            default:
                var check = _checks.FirstOrDefault(c => c.Id == name);
                return (check is null ? $"Error: there is no tool called {name}." : Limit(await RunCheckAsync(check, ct)), null);
        }
    }

    private async Task<(string, Answer?)> ReadAnswerAsync(JsonObject args, CancellationToken ct)
    {
        var (headline, explanation) = (Text(args, "headline"), Text(args, "explanation"));
        if (headline.Length == 0 || explanation.Length == 0) return ("Error: headline and explanation are required.", null);

        IFix? fix = null;
        if (Text(args, "fix_id") is { Length: > 0 } id && id != ToolSchemas.NoFix)
        {
            fix = _fixes.FirstOrDefault(f => f.Id == id);
            if (fix is null) return ($"Error: there is no fix called {id}. Call show_answer again.", null);
            if (await fix.WhyNotAsync(ct) is { } reason)
                return ($"Error: the fix {id} can't be used on this PC now: {reason} Call show_answer again with a different answer.", null);
        }

        var confidence = Enum.TryParse<Confidence>(Text(args, "confidence"), true, out var c) ? c : Confidence.Unsure;
        var needsHelper = args["needs_helper"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
        // A fix is one button. Steps beside it would leave the person unsure which to follow.
        var steps = fix is null ? Strings(args, "steps") : [];
        return ("Shown to the person.", new Answer(headline, explanation, confidence, steps, fix, needsHelper));
    }

    private async Task<string> RunCheckAsync(ICheck check, CancellationToken ct)
    {
        _ui.ShowProgress(check.Progress);
        string result;
        try { result = await check.RunAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException) { result = $"This check failed: {e.Message}"; }
        result = _redactor.Clean(result);
        Record(EntryKind.Check, check.Id, result);
        return result;
    }

    private Answer Show(Answer a)
    {
        var steps = a.Steps.Count == 0 ? "" : "\nSteps:\n" + string.Join("\n", a.Steps.Select((s, i) => $"{i + 1}. {s}"));
        var fix = a.Fix is null ? "" : $"\nSuggested fix: {a.Fix.Title}";
        Record(EntryKind.Answer, a.Headline, $"{a.Explanation}{steps}{fix}\nConfidence: {a.Confidence}");
        _history.Add(DateTime.Now, $"Told them: {a.Headline}");
        return a;
    }

    private void Record(EntryKind kind, string title, string text) => _log.Add(new LogEntry(DateTime.Now, kind, title, text));

    private static JsonObject Message(string role, string content) => new() { ["role"] = role, ["content"] = content };
    private static string Limit(string text) => text.Length <= MaxCheckLength ? text : text[..MaxCheckLength] + "\n[cut short]";
    private static string Text(JsonObject args, string name) => args[name]?.ToString().Trim() ?? "";

    private static List<string> Strings(JsonObject args, string name) =>
        (args[name] as JsonArray)?.Select(n => n?.ToString().Trim() ?? "").Where(s => s.Length > 0).ToList() ?? [];
}
