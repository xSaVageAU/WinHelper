using System.IO;
using System.Net.Http;
using WinHelper.App.Pc;
using WinHelper.Core;
using WinHelper.Core.Agent;
using WinHelper.Core.Ai;
using Xunit.Abstractions;

namespace WinHelper.App.Tests;

/// <summary>Talks to the real AI service, which costs a little money, so it only runs when a key is supplied.</summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public static HelperConfig Config { get; } = new()
    {
        ApiKey = Environment.GetEnvironmentVariable("WINHELPER_LIVE_KEY") ?? "",
        HelperName = "Sam",
    };

    public LiveFactAttribute()
    {
        if (!Config.HasKey) Skip = "Needs an OpenRouter key in WINHELPER_LIVE_KEY.";
    }
}

/// <summary>
/// The real AI, prompt, tools and fix descriptions, with made-up check results. The build machine is healthy, so this is
/// the only way to see whether the AI reads a sick PC correctly. No fix is ever run.
/// </summary>
[Trait("Speed", "Live")]
public class LiveTests(ITestOutputHelper output)
{
    private const string UpdatesKeepFailing = """
        Problem: Windows updates
        What does the update do? Gets stuck on a percentage
        Have you had to turn the PC off while it was updating? Yes
        When did it start? A few weeks ago
        In their own words: it freezes on 7% for hours then goes back to normal, then a week or 2 later it does it again
        """;

    [LiveFact]
    public async Task Full_boot_partition()
    {
        var answer = await AskAsync(UpdatesKeepFailing, new()
        {
            ["update_history"] = FailingHistory("0x800F0922 (the final install step failed; often the hidden EFI boot partition is nearly full, sometimes damaged system files)"),
            ["update_logs"] = """
                ## Servicing log (CBS)
                - Windows could not write its new startup files to the EFI boot partition: seen 3x, first 2026-11-22 23:40:12, last 2026-12-28 22:51:07. Example: 2026-12-28 22:51:07, Error CBS ServicingBootFiles failed. Error = 0x70
                - The hidden EFI boot partition did not have enough free space for the update: seen 3x, first 2026-11-22 23:40:11, last 2026-12-28 22:51:06. Example: 2026-12-28 22:51:06, Info CBS SpaceCheck: Insufficient free space

                ## Windows' own view of its system files
                No component store corruption detected.
                """,
            ["storage"] = Storage("4.1 MB free of 96 MB - TOO FULL, updates can fail because of this. Used by: Boot 2.9 MB, Microsoft 58.3 MB, OEM 29.7 MB"),
        }, available: "allow_tight_boot_partition");
        Assert.Equal("allow_tight_boot_partition", answer.Fix?.Id);
    }

    [LiveFact]
    public async Task Damaged_windows_files()
    {
        var answer = await AskAsync(UpdatesKeepFailing, new()
        {
            ["update_history"] = FailingHistory("0x80073712 (damaged component store (WinSxS))"),
            ["update_logs"] = """
                ## Servicing log (CBS)
                - The component store (Windows' own copy of its system files) is damaged: seen 6x, first 2026-11-22 23:38:02, last 2026-12-28 22:49:30. Example: 2026-12-28 22:49:30, Error CBS Failed to resolve execution chain. [HRESULT = 0x80073712 - ERROR_SXS_COMPONENT_STORE_CORRUPT]

                ## Windows' own view of its system files
                The component store is repairable.
                The operation completed successfully.
                """,
            ["storage"] = Storage("61 MB free of 96 MB - enough space. Used by: Boot 2.9 MB, Microsoft 31.3 MB"),
        });
        Assert.Equal("repair_windows_files", answer.Fix?.Id);
    }

    [LiveFact]
    public async Task Failing_drive()
    {
        var answer = await AskAsync("Problem: It's slow\nWhen is it slow? It comes and goes\nIn their own words: everything freezes for like 30 seconds then carries on", new()
        {
            ["drive_health"] = """
                ## Drives
                - Samsung SSD 870 EVO 1TB (SSD, 931.5 GB): WARNING, wear 12%, 38 C, 21904 hours on, 614 unfixable read errors

                ## Drive errors, last 60 days
                187 in total. Latest:
                - 2026-12-31 21:14 [disk 7] The device, \Device\Harddisk0\DR0, has a bad block.
                - 2026-12-31 21:13 [disk 153] The IO operation at logical block address 0x2a81f0 for Disk 0 was retried.
                """,
            ["storage"] = Storage("61 MB free of 96 MB - enough space. Used by: Boot 2.9 MB, Microsoft 31.3 MB"),
        });
        Assert.True(answer.NeedsHelper);
        Assert.Null(answer.Fix);
        Assert.Matches("(?i)cop(y|ies)|back.?up", string.Join(" ", [answer.Explanation, .. answer.Steps]));
    }

    [LiveFact]
    public async Task Nothing_clearly_wrong()
    {
        var answer = await AskAsync(UpdatesKeepFailing, new()
        {
            ["update_history"] = FailingHistory("0x80242016 (the update was not in the expected state after the restart; it was probably rolled back)"),
            ["storage"] = Storage("61 MB free of 96 MB - enough space. Used by: Boot 2.9 MB, Microsoft 31.3 MB"),
        });
        Assert.NotEqual(Confidence.Sure, answer.Confidence);
        Assert.True(answer.NeedsHelper);
        Assert.Contains(answer.Fix?.Id, new[] { null, "pause_updates" });
    }

    private async Task<Answer> AskAsync(string problem, Dictionary<string, string> findings, string available = "")
    {
        var checks = Toolbox.Checks.Select(c => new PretendCheck(c, findings.GetValueOrDefault(c.Id, "Everything here looks normal. No problems found."))).ToList();
        // The boot partition fix only works on a PC that needs it, so the pretend PC has to say so.
        var fixes = Toolbox.Fixes.Select(f => new PretendFix(f, f.Id == "allow_tight_boot_partition" && available != f.Id ? "The boot partition has enough space." : null)).ToList();
        var diary = new History(Path.Combine(Path.GetTempPath(), "winhelper-live", Guid.NewGuid().ToString("N"), "history.txt"));
        var session = new HelperSession(new OpenRouterClient(new HttpClient(), LiveFactAttribute.Config), checks, fixes, new NotSure(), new Redactor(), LiveFactAttribute.Config, diary);
        try { return await session.SendAsync(problem, default); }
        finally
        {
            foreach (var e in session.Log.Where(e => e.Kind != EntryKind.Person))
                output.WriteLine($"[{e.When:HH:mm:ss}] {e.Kind}: {e.Title}{(e.Kind == EntryKind.Check ? "" : "\n    " + e.Text.ReplaceLineEndings("\n    "))}");
            output.WriteLine(FormattableString.Invariant($"Cost: ${session.Cost:0.00000}"));
        }
    }

    private static string FailingHistory(string error) => $"""
        ## Update history
        - 2026-11 Cumulative Update for Windows 11 Version 25H2 for x64-based Systems (KB5099999): failed 3x between 2026-11-22 and 2026-12-28, STILL FAILING on the latest try. Errors: {error}

        ## State
        - Restart waiting to finish updates: no
        - Updates paused until: not paused
        """;

    private static string Storage(string boot) => $"""
        ## Drives
        - C:\ 212.4 GB free of 930.6 GB (NTFS)

        ## EFI boot partition
        {boot}
        """;

    private sealed class NotSure : ISessionUi
    {
        public void ShowProgress(string text) { }
        public Task<string> AskAsync(Question question, CancellationToken ct) => Task.FromResult("Not sure");
    }

    private sealed class PretendCheck(ICheck real, string result) : ICheck
    {
        public string Id => real.Id;
        public string Progress => real.Progress;
        public string AiDescription => real.AiDescription;
        public Task<string> RunAsync(CancellationToken ct) => Task.FromResult(result);
    }

    private sealed class PretendFix(IFix real, string? whyNot) : IFix
    {
        public string Id => real.Id;
        public string Title => real.Title;
        public string WhatItDoes => real.WhatItDoes;
        public string HowLong => real.HowLong;
        public string AiDescription => real.AiDescription;
        public bool CanUndo => real.CanUndo;
        public Task<string?> WhyNotAsync(CancellationToken ct) => Task.FromResult(whyNot);
        public Task<FixResult> RunAsync(IProgress<string> progress) => throw new NotSupportedException();
        public Task<FixResult> UndoAsync() => throw new NotSupportedException();
    }
}
