namespace WinHelper.Core;

/// <summary>
/// A short diary kept on the PC. Most fixes need a restart, and update problems can take weeks to come back,
/// so without this the app would suggest the same things again.
/// </summary>
public sealed class History(string path)
{
    private const int Keep = 40;

    public IReadOnlyList<string> Read()
    {
        try { return File.Exists(path) ? File.ReadAllLines(path).TakeLast(Keep).ToList() : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public void Add(DateTime when, string text)
    {
        var line = $"{when:yyyy-MM-dd HH:mm} {text.ReplaceLineEndings(" ")}";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, [.. Read().TakeLast(Keep - 1), line]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // Nice to have; never worth stopping for.
    }
}
