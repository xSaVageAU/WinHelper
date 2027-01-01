using WinHelper.Core;

namespace WinHelper.App.Pc;

/// <summary>Base for checks: keeps slow Windows calls off the screen's thread.</summary>
internal abstract class PcCheck(string id, string progress, string aiDescription) : ICheck
{
    public string Id => id;
    public string Progress => progress;
    public string AiDescription => aiDescription;

    public Task<string> RunAsync(CancellationToken ct) => Task.Run(async () =>
    {
        var sections = new Sections(ct);
        await ReadAsync(sections, ct);
        return sections.ToString();
    }, ct);

    protected virtual Task ReadAsync(Sections s, CancellationToken ct)
    {
        Read(s);
        return Task.CompletedTask;
    }

    protected virtual void Read(Sections s) { }
}
