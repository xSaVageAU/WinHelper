namespace WinHelper.Core;

/// <summary>Looks at one area of the PC. Must never change anything.</summary>
public interface ICheck
{
    string Id { get; }

    /// <summary>Shown while it runs, in plain words: "Looking at your update history".</summary>
    string Progress { get; }

    /// <summary>Tells the AI what this check returns and when to use it.</summary>
    string AiDescription { get; }

    Task<string> RunAsync(CancellationToken ct);
}

public sealed record FixResult(bool Worked, string Summary, string Details = "", bool RestartNeeded = false);

/// <summary>
/// One change the app knows how to make. The AI can only suggest a fix by its ID: the wording the person
/// agrees to, and everything the fix does, are written here in code.
/// </summary>
public interface IFix
{
    string Id { get; }
    string Title { get; }

    /// <summary>What will happen, for the person deciding whether to allow it.</summary>
    string WhatItDoes { get; }

    string HowLong { get; }
    string AiDescription { get; }
    bool CanUndo { get; }

    /// <summary>Null when it is safe and useful to run now; otherwise the reason it isn't.</summary>
    Task<string?> WhyNotAsync(CancellationToken ct);

    Task<FixResult> RunAsync(IProgress<string> progress);
    Task<FixResult> UndoAsync();
}
