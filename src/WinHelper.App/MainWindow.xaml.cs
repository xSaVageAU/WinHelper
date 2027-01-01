using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using WinHelper.App.Pc;
using WinHelper.App.Views;
using WinHelper.Core;
using WinHelper.Core.Agent;
using WinHelper.Core.Ai;

namespace WinHelper.App;

public partial class MainWindow : Window, ISessionUi
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(100) };

    private readonly HelperConfig _config;
    private readonly string _helper;
    private CancellationTokenSource _stop = new();
    private HelperSession _session;
    private Page? _working;
    private bool _fixing;

    public MainWindow(HelperConfig config)
    {
        InitializeComponent();
        _config = config;
        _helper = config.HelperOr("your helper");
        _session = NewSession();
        Report.Content = $"Make a report for {_helper}";
        ShowHome();
    }

    private HelperSession NewSession() => new(new OpenRouterClient(Http, _config), Toolbox.Checks, Toolbox.Fixes, this,
        new Redactor(Environment.UserName, Environment.MachineName), _config,
        new History(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WinHelper", "history.txt")));

    private void Show(Page page)
    {
        _working = null;
        Screen.Content = page;
        Scroller.ScrollToTop();
    }

    private void ShowWorking(string title, string body)
    {
        var page = Page.Working(title, body);
        Show(page);
        _working = page;
    }

    private void ShowHome() => Show(Page.Home(
        kind => _ = AskIntakeAsync(kind),
        text => _ = WorkAsync(ct => _session.SendAsync(Intake.Describe(null, [], text), ct))));

    private async Task AskIntakeAsync(ProblemKind kind)
    {
        var ct = _stop.Token;
        try
        {
            var answers = new List<(string, string)>();
            foreach (var question in kind.Questions) answers.Add((question.Text, await AskAsync(question, ct)));
            var ownWords = await AskLastAsync(ct);
            await WorkAsync(c => _session.SendAsync(Intake.Describe(kind, answers, ownWords), c));
        }
        catch (OperationCanceledException) { }
    }

    private Task<string> AskLastAsync(CancellationToken ct) => WaitFor(done => new Page("Anything else you noticed?",
            "Like a message on the screen, or something you changed just before it started.")
        .Button("No, have a look", () => done(""), main: true)
        .Entry("Something else", "Have a look", done), ct);

    private async Task<string> WaitFor(Func<Action<string>, Page> build, CancellationToken ct)
    {
        var answer = new TaskCompletionSource<string>();
        await using var _ = ct.Register(() => answer.TrySetCanceled(ct));
        Show(build(text => answer.TrySetResult(text)));
        return await answer.Task;
    }

    public void ShowProgress(string text) => Dispatcher.Invoke(() => _working?.Update(text));

    public async Task<string> AskAsync(Question question, CancellationToken ct)
    {
        var wasWorking = _working is not null;
        var answer = await WaitFor(done => Page.Ask(question, done), ct);
        if (wasWorking) ShowLooking();
        return answer;
    }

    private void ShowLooking() => ShowWorking("Having a look...", "This usually takes a minute or two. I'm only looking, not changing anything.");

    /// <summary>Shows the working screen while the AI works, then its answer, or a plain explanation if it couldn't.</summary>
    private async Task WorkAsync(Func<CancellationToken, Task<Answer>> work)
    {
        var ct = _stop.Token;
        ShowLooking();
        try
        {
            ShowAnswer(await work(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (AiException e)
        {
            _session.RecordProblem(e.Message);
            ShowAiProblem(e.Problem);
        }
        catch (Exception e)
        {
            // Without this the screen would say "having a look" forever.
            _session.RecordProblem(e.ToString());
            ShowAiProblem(AiProblem.Other);
        }
    }

    private void ShowAnswer(Answer answer) => Show(Page.Result(answer, _helper, ConfirmFix, ShowSorted,
        text => _ = WorkAsync(ct => _session.SendAsync(text, ct)), () => _ = MakeReportAsync()));

    private void ShowSorted() => Show(new Page("Glad that's sorted", "If it comes back, open this app again and tell me what happened.")
        .Button("Close", Close, main: true));

    private void ShowAiProblem(AiProblem problem)
    {
        var (title, body, retry) = problem switch
        {
            AiProblem.Offline => ("I can't get online", "I need the internet to work out what's wrong. I can still check the PC and write a report without it.", true),
            AiProblem.BadKey => ("The app isn't set up yet", $"If you opened this from inside a zip file, take everything out into a normal folder first. Otherwise, let {_helper} know.", false),
            AiProblem.OutOfCredit => ("The app has run out of credit", $"Let {_helper} know it needs a top-up. I can still check the PC and write a report.", false),
            _ => ("I couldn't get an answer", "The service I use is having trouble. Try again in a minute.", true),
        };
        var page = new Page(title, body);
        if (retry) page.Button("Try again", () => _ = WorkAsync(_session.ResumeAsync), main: true);
        page.Button($"Make a report for {_helper}", () => _ = MakeReportAsync(), main: !retry);
        if (problem == AiProblem.Offline && Toolbox.Fixes.FirstOrDefault(f => f.Id == "refresh_internet") is { } refresh)
            page.Button(refresh.Title, () => ConfirmFix(refresh));
        Show(page);
    }

    private void ConfirmFix(IFix fix) => Show(new Page(fix.Title + "?", fix.WhatItDoes)
        .Note($"How long: {fix.HowLong}.")
        .Button("Yes, do it", () => _ = RunFixAsync(fix), main: true)
        .Button("No, don't", () => _ = WorkAsync(ct => _session.SendAsync($"I don't want to run the fix \"{fix.Title}\". What else can I do?", ct))));

    private async Task RunFixAsync(IFix fix)
    {
        ShowWorking("Working on it...", $"How long: {fix.HowLong.ToLowerInvariant()}. Please leave the PC on and this window open.");
        var result = await DuringFixAsync(() => fix.RunAsync(new Progress<string>(ShowProgress)));
        _session.RecordFix(fix, result);

        var page = new Page(result.Worked ? "Done" : "That didn't work", result.Summary);
        if (result.RestartNeeded && result.Worked)
        {
            page.Note("Save anything you have open, then restart from the Start menu. If the problem comes back, even weeks later, open this app again. It remembers what we tried.")
                .Button("OK, I'll restart", Close, main: true);
        }
        else if (result.Worked)
        {
            page.Button("That sorted it", ShowSorted, main: true);
            page.Button("It's still happening", () => _ = WorkAsync(ct => _session.SendAsync("The fix ran, but the problem is still happening.", ct)));
        }
        else page.Button("What now?", () => _ = WorkAsync(ct => _session.SendAsync("The fix didn't work. What should I do now?", ct)), main: true);
        if (fix.CanUndo && result.Worked) page.Button("Undo it", () => _ = UndoFixAsync(fix));
        Show(page);
    }

    private async Task UndoFixAsync(IFix fix)
    {
        ShowWorking("Putting it back...", "This only takes a moment.");
        var result = await DuringFixAsync(fix.UndoAsync);
        _session.RecordFix(fix, result, undone: true);
        Show(new Page(result.Worked ? "It's back to how it was" : "I couldn't undo that", result.Summary)
            .Button("What else can I try?", () => _ = WorkAsync(ct => _session.SendAsync("I undid the fix. What else can I try?", ct)), main: true));
    }

    private async Task<FixResult> DuringFixAsync(Func<Task<FixResult>> work)
    {
        _fixing = true;
        Footer.IsEnabled = false;
        try { return await work(); }
        finally
        {
            _fixing = false;
            Footer.IsEnabled = true;
        }
    }

    private async Task MakeReportAsync()
    {
        var ct = Restart();
        ShowWorking("Making the report...", "I'm checking the rest of the PC so nothing is missing. This can take a few minutes.");
        try
        {
            await _session.RunRemainingChecksAsync(ct);
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"WinHelper report {DateTime.Now:yyyy-MM-dd HHmm}.txt");
            await File.WriteAllTextAsync(path, ReportBuilder.Build(_session, DateTime.Now), ct);
            Show(new Page("Your report is ready", $"It's on your desktop, called \"{Path.GetFileName(path)}\". Send that file to {_helper}.")
                .Note("It has details about your PC and what we tried. It doesn't include your personal files or passwords.")
                .Button("Show me the file", () => OpenExplorer($"/select,\"{path}\""), main: true)
                .Button("Read it first", () => OpenNotepad(path)));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Show(new Page("I couldn't save the report", "Something stopped me putting it on your desktop. Security software sometimes does this.")
                .Note(e.Message)
                .Button("Try again", () => _ = MakeReportAsync(), main: true));
        }
    }

    private static void OpenExplorer(string arguments) =>
        Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), arguments);

    private static void OpenNotepad(string path) =>
        Process.Start(Path.Combine(Environment.SystemDirectory, "notepad.exe"), $"\"{path}\"");

    /// <summary>Stops whatever is running and gives the next piece of work a fresh token.</summary>
    private CancellationToken Restart()
    {
        _stop.Cancel();
        _stop = new CancellationTokenSource();
        return _stop.Token;
    }

    private void OnReport(object sender, RoutedEventArgs e) => _ = MakeReportAsync();

    private void OnStartOver(object sender, RoutedEventArgs e)
    {
        Restart();
        _session = NewSession();
        ShowHome();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_fixing && MessageBox.Show(this, "I'm still working on the fix. Closing now could leave it half done.\n\nClose anyway?", "WinHelper",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            e.Cancel = true;
        base.OnClosing(e);
    }
}
