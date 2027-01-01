using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using WinHelper.Core;
using WinHelper.Core.Agent;

namespace WinHelper.App.Views;


/// <summary>
/// One simple screen: a heading, some text, then things to press. Every screen in the app is one of these,
/// so they all look and behave the same.
/// </summary>
public sealed class Page : StackPanel
{
    private TextBlock? _live;

    public Page(string title, string? body = null)
    {
        Add(new TextBlock { Text = title }, "Title");
        if (!string.IsNullOrWhiteSpace(body)) Text(body);
    }

    public static Page Home(Action<ProblemKind> onKind, Action<string> onText)
    {
        var page = new Page("What's going on with your PC?", "Pick the closest one, or describe it in your own words.");
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(-6, 20, -6, 8) };
        foreach (var kind in Intake.Kinds)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock
            {
                Text = kind.Icon, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 22, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center,
            });
            content.Children.Add(new TextBlock { Text = kind.Label, VerticalAlignment = VerticalAlignment.Center });
            var button = new Button { Content = content, Margin = new Thickness(6), Padding = new Thickness(18, 20, 18, 20) };
            AutomationProperties.SetName(button, kind.Label);
            button.SetResourceReference(StyleProperty, "Choice");
            button.Click += (_, _) => onKind(kind);
            grid.Children.Add(button);
        }
        page.Children.Add(grid);
        return page.Entry("Or tell me what's happening", "Have a look", onText);
    }

    public static Page Ask(Question question, Action<string> onAnswer)
    {
        var page = new Page(question.Text);
        foreach (var option in question.Options) page.Button(option, () => onAnswer(option));
        return page.Entry("Something else", "Next", onAnswer);
    }

    public static Page Working(string title, string body)
    {
        var page = new Page(title, body);
        var bar = new ProgressBar { IsIndeterminate = true, Height = 6, Margin = new Thickness(0, 28, 0, 14), BorderThickness = new Thickness(0) };
        bar.SetResourceReference(Control.ForegroundProperty, "Accent");
        bar.SetResourceReference(Control.BackgroundProperty, "Line");
        page.Children.Add(bar);
        page._live = new TextBlock { Text = "Getting started" };
        AutomationProperties.SetLiveSetting(page._live, AutomationLiveSetting.Polite);
        page.Add(page._live, "Body");
        return page;
    }

    public static Page Result(Answer answer, string helper, Action<IFix> onFix, Action onHelped, Action<string> onMore, Action onReport)
    {
        var page = new Page(answer.Headline, answer.Explanation);
        if (answer.Confidence != Confidence.Sure)
            page.Note(answer.Confidence == Confidence.Likely ? "I'm fairly sure about this, but not certain." : "I'm not certain about this one.");
        page.Steps(answer.Steps);

        if (answer.Fix is { } fix) page.Button($"Fix it for me: {fix.Title}", () => onFix(fix), main: true);
        if (answer.NeedsHelper)
            page.Button($"Make a report for {helper}", onReport, main: answer.Fix is null);
        if (answer.Steps.Count > 0) page.Button("That sorted it", onHelped);
        return page.Entry("Ask something, or tell me what happened", "Send", onMore);
    }

    public Page Text(string text)
    {
        Add(new TextBlock { Text = text, Margin = new Thickness(0, 12, 0, 0) }, "Body");
        return this;
    }

    public Page Note(string text)
    {
        Add(new TextBlock { Text = text, Margin = new Thickness(0, 12, 0, 0) }, "Note");
        return this;
    }

    public Page Steps(IReadOnlyList<string> steps)
    {
        for (var i = 0; i < steps.Count; i++)
        {
            var row = new DockPanel { Margin = new Thickness(0, i == 0 ? 20 : 10, 0, 0) };
            var number = new TextBlock { Text = $"{i + 1}.", Width = 30, FontWeight = FontWeights.SemiBold };
            number.SetResourceReference(StyleProperty, "Body");
            var text = new TextBlock { Text = steps[i] };
            text.SetResourceReference(StyleProperty, "Body");
            row.Children.Add(number);
            row.Children.Add(text);
            Children.Add(row);
        }
        return this;
    }

    public Page Button(string label, Action onClick, bool main = false)
    {
        var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap };
        var button = new Button { Content = text, Margin = new Thickness(0, Children[^1] is Button ? 10 : 24, 0, 0) };
        AutomationProperties.SetName(button, label);
        button.SetResourceReference(StyleProperty, main ? "Main" : "Choice");
        button.Click += (_, _) => onClick();
        Children.Add(button);
        return this;
    }

    public Page Entry(string label, string action, Action<string> onText)
    {
        var caption = new Label { Content = new AccessText { Text = label }, Padding = new Thickness(0, 24, 0, 6), FontSize = 15 };
        caption.SetResourceReference(Control.ForegroundProperty, "Soft");
        var box = new TextBox { MinHeight = 48 };
        box.SetResourceReference(StyleProperty, "Entry");
        caption.Target = box;
        var send = new Button { Content = action, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, IsEnabled = false, IsDefault = true };
        send.SetResourceReference(StyleProperty, "Main");
        box.TextChanged += (_, _) => send.IsEnabled = box.Text.Trim().Length > 0;
        send.Click += (_, _) => onText(box.Text.Trim());

        var row = new DockPanel();
        DockPanel.SetDock(send, Dock.Right);
        row.Children.Add(send);
        row.Children.Add(box);
        Children.Add(caption);
        Children.Add(row);
        return this;
    }

    /// <summary>Changes the progress line on a Working screen.</summary>
    public void Update(string text)
    {
        if (_live is not null) _live.Text = text;
    }

    private void Add(TextBlock text, string style)
    {
        text.SetResourceReference(StyleProperty, style);
        Children.Add(text);
    }
}
