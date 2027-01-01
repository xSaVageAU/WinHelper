using System.IO;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WinHelper.Core;
using Xunit.Abstractions;

namespace WinHelper.App.Tests;

/// <summary>Clicks through the real window on a real PC, with a stand-in for the AI service.</summary>
[Collection("pc")]
public class WindowTests(ITestOutputHelper output)
{
    [BuildMachineFact]
    public void Someone_can_go_from_a_problem_to_a_fix_and_a_report() => OnUiThread(async () =>
    {
        using var ai = new FakeAi(
            """{"tool_calls":[{"id":"a","type":"function","function":{"name":"update_history","arguments":"{}"}},{"id":"b","type":"function","function":{"name":"storage","arguments":"{}"}}]}""",
            """{"tool_calls":[{"id":"c","type":"function","function":{"name":"ask_user","arguments":"{\"question\":\"Does it get stuck at about the same number each time?\",\"options\":[\"Yes\",\"No\",\"Not sure\"]}"}}]}""",
            """{"tool_calls":[{"id":"d","type":"function","function":{"name":"show_answer","arguments":"{\"headline\":\"The same update keeps failing and undoing itself\",\"explanation\":\"Windows has tried one update three times since November. Each time it fails during the restart, puts everything back, then tries again a week or two later. That's why it keeps freezing on a low number.\",\"confidence\":\"likely\",\"steps\":[],\"fix_id\":\"pause_updates\",\"needs_helper\":true}"}}]}""",
            """{"tool_calls":[{"id":"e","type":"function","function":{"name":"show_answer","arguments":"{\"headline\":\"Sam should take a look at this one\",\"explanation\":\"The update is still failing and the next step needs someone who knows the PC.\",\"confidence\":\"sure\",\"steps\":[\"Press the button below to make a report\",\"Send the file to Sam\"],\"fix_id\":\"none\",\"needs_helper\":true}"}}]}""");
        var window = new MainWindow(new HelperConfig { ApiKey = "test", BaseUrl = ai.Url, HelperName = "Sam" });
        window.Show();

        await Shot(window, "1-home");
        await Press(window, "Windows updates");
        await Shot(window, "2-question");
        await Press(window, "Fails and undoes itself");
        await Press(window, "Yes");
        await Press(window, "A few weeks ago");
        await Shot(window, "3-anything-else");
        await Press(window, "No, have a look");
        await Shot(window, "4-looking");
        await Press(window, "Not sure");
        await Find(window, "Make a report for Sam", inPage: true);
        await Shot(window, "5-answer");
        await Press(window, "Do it for me: Pause updates for 2 weeks");
        await Shot(window, "6-confirm");
        await Press(window, "Yes, do it");
        await Find(window, "Undo it");
        await Shot(window, "7-done");
        Assert.NotNull(PausedUntil());
        await Press(window, "Undo it");
        await Find(window, "What else can I try?");
        Assert.Null(PausedUntil());
        await Press(window, "What else can I try?");
        await Find(window, "That sorted it");
        await Shot(window, "8-needs-helper");
        await Press(window, "Make a report for Sam", inPage: true);
        await Find(window, "Show me the file");
        await Shot(window, "9-report");

        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var report = File.ReadAllText(Directory.GetFiles(desktop, "WinHelper report*.txt").Single());
        PcTests.Save("report.txt", report);
        Assert.Contains("Undid: Pause updates for 2 weeks", report);
        foreach (var check in Pc.Toolbox.Checks) Assert.Contains($"--- {check.Id} (", report);
        window.Close();
    });

    [Fact]
    public void Missing_setup_is_explained() => OnUiThread(async () =>
    {
        var window = new MainWindow(new HelperConfig());
        window.Show();
        await Press(window, "It's slow");
        await Press(window, "In games");
        await Press(window, "Today");
        await Press(window, "No, have a look");
        await Find(window, "Make a report for your helper", inPage: true);
        await Shot(window, "10-not-set-up");
        window.Close();
    });

    /// <summary>The real window, real checks on this machine and the real AI. Stops before running any fix.</summary>
    [LiveFact, Trait("Speed", "Live")]
    public void Real_ai_answers_in_the_real_window() => OnUiThread(async () =>
    {
        var window = new MainWindow(LiveFactAttribute.Config);
        window.Show();
        await Press(window, "It's slow");
        await Press(window, "All the time");
        await Press(window, "In the last week");
        await Press(window, "No, have a look");

        // "Next" means the AI asked something, "Send" means it has answered.
        for (var i = 0; i < 3000 && !Labels().Contains("Send"); i++)
        {
            if (Labels().Contains("Next"))
            {
                await Shot(window, $"live-question-{i}");
                await Press(window, Labels().First(), inPage: true);
            }
            await Task.Delay(100);
        }
        await Shot(window, "live-answer");
        var text = string.Join("\n", Descendants((DependencyObject)window.FindName("Screen")).OfType<TextBlock>().Select(t => t.Text));
        output.WriteLine(text);
        Assert.Contains("Send", Labels());
        window.Close();

        List<string> Labels() => [.. Descendants((DependencyObject)window.FindName("Screen")).OfType<Button>()
            .Select(b => AutomationProperties.GetName(b) is { Length: > 0 } n ? n : b.Content as string ?? "")];
    });

    private static object? PausedUntil()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings");
        return key?.GetValue("PauseUpdatesExpiryTime");
    }

    private static async Task Press(MainWindow window, string name, bool inPage = false)
    {
        var button = await Find(window, name, inPage);
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        await Task.Delay(100);
    }

    private static async Task<Button> Find(MainWindow window, string name, bool inPage = false)
    {
        var root = inPage ? (DependencyObject)window.FindName("Screen") : window;
        for (var i = 0; i < 1800; i++)
        {
            if (Descendants(root).OfType<Button>().FirstOrDefault(b => (AutomationProperties.GetName(b) is { Length: > 0 } n ? n : b.Content as string) == name) is { } found) return found;
            await Task.Delay(100);
        }
        throw new InvalidOperationException($"There was no \"{name}\" button. On screen: " +
            string.Join(" / ", Descendants(window).OfType<TextBlock>().Select(t => t.Text)));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    private static async Task Shot(MainWindow window, string name)
    {
        await Task.Delay(300);
        if (Environment.GetEnvironmentVariable("WINHELPER_TEST_OUTPUT") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        var content = (FrameworkElement)window.Content;
        var picture = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            var area = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
            draw.DrawRectangle(window.Background, null, area);
            draw.DrawRectangle(new VisualBrush(content) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, area);
        }
        picture.Render(visual);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }

    private static readonly Lazy<Dispatcher> Ui = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.Result;
    });

    private static void OnUiThread(Func<Task> test) => Ui.Value.InvokeAsync(test).Task.Unwrap().GetAwaiter().GetResult();

    private sealed class FakeAi : IDisposable
    {
        private readonly HttpListener _listener = new();
        public string Url => "http://localhost:18734/v1";

        public FakeAi(params string[] messages)
        {
            _listener.Prefixes.Add("http://localhost:18734/");
            _listener.Start();
            _ = Task.Run(async () =>
            {
                foreach (var message in messages)
                {
                    var context = await _listener.GetContextAsync();
                    await Task.Delay(700);
                    var body = JsonNode.Parse(message)!.AsObject();
                    body["role"] = "assistant";
                    var reply = new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = body }) };
                    await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(reply.ToJsonString()));
                    context.Response.Close();
                }
            });
        }

        public void Dispose() => _listener.Close();
    }
}
