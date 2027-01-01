using System.Text.Json.Nodes;
using WinHelper.Core.Agent;
using WinHelper.Core.Ai;

namespace WinHelper.Core.Tests;

public class SessionTests
{
    private readonly ScriptedAi _ai = new();
    private readonly FakeUi _ui = new();
    private readonly FakeCheck _check = new("storage", "C: has space. File C:\\Users\\bobby\\x.txt");
    private readonly FakeFix _fix = new("pause_updates");

    private readonly History _history = new(Path.Combine(Path.GetTempPath(), "winhelper-tests", Guid.NewGuid().ToString("N"), "history.txt"));

    private HelperSession Session(params ICheck[] more) =>
        new(_ai, [_check, .. more], [_fix], _ui, new Redactor("bobby"), new HelperConfig { HelperName = "Sam" }, _history);

    [Fact]
    public async Task Remembers_what_was_tried_last_time()
    {
        Session().RecordFix(_fix, new FixResult(true, "Paused."));
        _ai.Calls(("show_answer", Answer()));
        var later = Session();
        await later.SendAsync("it's back", default);

        Assert.Contains("Ran the fix pause_updates. It finished.", _ai.Requests[0].ToJsonString());
        Assert.Contains("Ran the fix pause_updates. It finished.", ReportBuilder.Build(later, DateTime.Now));
    }

    [Fact]
    public void History_does_not_grow_forever()
    {
        for (var i = 0; i < 100; i++) _history.Add(DateTime.Now, $"entry {i}\nsecond line");
        Assert.Equal(40, _history.Read().Count);
        Assert.EndsWith("entry 99 second line", _history.Read()[^1]);
    }

    [Fact]
    public async Task Runs_checks_asks_a_question_then_answers()
    {
        _ai.Calls(("storage", "{}"), ("ask_user", """{"question":"Is it on now?","options":["Yes","No"]}"""));
        _ai.Calls(("show_answer", Answer(fix: "pause_updates")));

        var session = Session();
        var answer = await session.SendAsync("updates keep failing", default);

        Assert.Equal("Found it", answer.Headline);
        Assert.Same(_fix, answer.Fix);
        Assert.Empty(answer.Steps);
        Assert.Equal("Is it on now?", _ui.Asked.Single().Text);
        AssertEveryCallHasAResult(_ai.Requests[1]);
        Assert.Equal([EntryKind.Person, EntryKind.Check, EntryKind.Question, EntryKind.Answer], session.Log.Select(e => e.Kind));
    }

    [Fact]
    public async Task Personal_details_never_reach_the_ai()
    {
        _ai.Calls(("storage", "{}"));
        _ai.Calls(("show_answer", Answer()));
        var session = Session();
        await session.SendAsync("I'm Bobby, email bobby@example.com", default);

        Assert.DoesNotContain("bobby", _ai.Requests[^1].ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bobby", ReportBuilder.Build(session, DateTime.Now), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Ai_cannot_offer_a_fix_that_does_not_apply()
    {
        _fix.Reason = "There is plenty of space.";
        _ai.Calls(("show_answer", Answer(fix: "pause_updates")));
        _ai.Calls(("show_answer", Answer()));

        var answer = await Session().SendAsync("help", default);

        Assert.Null(answer.Fix);
        Assert.Contains("plenty of space", _ai.Requests[1].ToJsonString());
    }

    [Fact]
    public async Task Made_up_tools_and_broken_arguments_are_sent_back_not_run()
    {
        _ai.Calls(("run_command", """{"command":"format c:"}"""), ("ask_user", "{not json"));
        _ai.Calls(("show_answer", Answer(fix: "format_drive")));
        _ai.Calls(("show_answer", Answer()));

        Assert.Equal("Found it", (await Session().SendAsync("help", default)).Headline);
        Assert.Contains("no tool called run_command", _ai.Requests[1].ToJsonString());
        Assert.Contains("no fix called format_drive", _ai.Requests[2].ToJsonString());
        Assert.Empty(_ui.Asked);
    }

    [Fact]
    public async Task Carries_on_after_the_connection_drops()
    {
        _ai.Calls(("storage", "{}"));
        _ai.Fails(AiProblem.Offline);
        _ai.Calls(("show_answer", Answer()));
        var session = Session();

        await Assert.ThrowsAsync<AiException>(() => session.SendAsync("help", default));
        Assert.Equal("Found it", (await session.ResumeAsync(default)).Headline);
        Assert.Equal(1, _check.Runs);
    }

    [Fact]
    public async Task Stops_if_the_ai_never_answers()
    {
        for (var i = 0; i < 30; i++) _ai.Calls(("storage", "{}"));
        var answer = await Session().SendAsync("help", default);
        Assert.True(answer.NeedsHelper);
        Assert.Equal(14, _ai.Requests.Count);
    }

    [Fact]
    public async Task Report_works_without_the_ai_and_survives_a_broken_check()
    {
        var broken = new FakeCheck("crashes", "") { Error = "no access" };
        var session = Session(broken);
        session.RecordFix(_fix, new FixResult(true, "Paused."));
        await session.RunRemainingChecksAsync(default);
        await session.RunRemainingChecksAsync(default);

        var report = ReportBuilder.Build(session, DateTime.Now);
        Assert.Empty(_ai.Requests);
        Assert.Equal(1, _check.Runs);
        Assert.Contains("C: has space", report);
        Assert.Contains("This check failed: no access", report);
        Assert.Contains("Paused.", report);
    }

    private static string Answer(string fix = "none") => new JsonObject
    {
        ["headline"] = "Found it", ["explanation"] = "It is this.", ["confidence"] = "likely",
        ["steps"] = new JsonArray("Do this"), ["fix_id"] = fix, ["needs_helper"] = false,
    }.ToJsonString();

    private static void AssertEveryCallHasAResult(JsonArray messages)
    {
        var calls = messages.SelectMany(m => m!["tool_calls"] as JsonArray ?? []).Select(c => c!["id"]!.ToString());
        var results = messages.Where(m => m!["role"]!.ToString() == "tool").Select(m => m!["tool_call_id"]!.ToString());
        Assert.Equal(calls, results);
    }

    private sealed class ScriptedAi : IAiClient
    {
        private readonly Queue<Func<AiReply>> _replies = new();
        private int _id;
        public List<JsonArray> Requests { get; } = [];

        public void Calls(params (string Name, string Args)[] calls)
        {
            var list = new JsonArray();
            foreach (var (name, args) in calls)
                list.Add(new JsonObject { ["id"] = $"c{_id++}", ["type"] = "function", ["function"] = new JsonObject { ["name"] = name, ["arguments"] = args } });
            var message = new JsonObject { ["role"] = "assistant", ["content"] = null, ["tool_calls"] = list };
            _replies.Enqueue(() => new AiReply(message, 0.001));
        }

        public void Fails(AiProblem problem) => _replies.Enqueue(() => throw new AiException(problem, "failed"));

        public Task<AiReply> CompleteAsync(JsonArray messages, JsonArray tools, CancellationToken ct)
        {
            Requests.Add((JsonArray)messages.DeepClone());
            return Task.FromResult(_replies.Dequeue()());
        }
    }

    private sealed class FakeUi : ISessionUi
    {
        public List<Question> Asked { get; } = [];
        public void ShowProgress(string text) { }
        public Task<string> AskAsync(Question question, CancellationToken ct)
        {
            Asked.Add(question);
            return Task.FromResult("Yes");
        }
    }

    private sealed class FakeCheck(string id, string result) : ICheck
    {
        public int Runs { get; private set; }
        public string? Error { get; init; }
        public string Id => id;
        public string Progress => "Looking";
        public string AiDescription => "A check";
        public Task<string> RunAsync(CancellationToken ct)
        {
            Runs++;
            return Error is null ? Task.FromResult(result) : throw new InvalidOperationException(Error);
        }
    }

    private sealed class FakeFix(string id) : IFix
    {
        public string? Reason { get; set; }
        public string Id => id;
        public string Title => "Pause";
        public string WhatItDoes => "Pauses";
        public string HowLong => "Now";
        public string AiDescription => "Pauses updates";
        public bool CanUndo => false;
        public Task<string?> WhyNotAsync(CancellationToken ct) => Task.FromResult(Reason);
        public Task<FixResult> RunAsync(IProgress<string> progress) => throw new NotSupportedException();
        public Task<FixResult> UndoAsync() => throw new NotSupportedException();
    }
}
