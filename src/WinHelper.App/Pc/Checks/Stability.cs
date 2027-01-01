using System.IO;

namespace WinHelper.App.Pc.Checks;

internal sealed class CrashesCheck() : PcCheck("crashes", "Looking for crashes and sudden restarts",
    "Blue screens, sudden power-offs, hardware error reports, graphics resets and crashing or freezing programs over the last 30 days.")
{
    protected override void Read(Sections s) => s
        .Add("Blue screens", () => Events.Format(Events.Read("System", Events.From("Microsoft-Windows-WER-SystemErrorReporting", 1001), 30, 10)))
        .Add("Turned off without shutting down", () =>
        {
            var found = Events.Read("System", Events.From("Microsoft-Windows-Kernel-Power", 41), 30, 50);
            // The first value is the blue screen code; 0 means the power was cut, the button was held, or it locked up.
            return Sections.Lines(found.Take(12).Select(e =>
                $"{e.When:yyyy-MM-dd HH:mm} {(e.Values.FirstOrDefault() is { } code and not "0" ? $"after blue screen code {code}" : "no blue screen: power cut, button held, or hard freeze")}"));
        })
        .Add("Hardware errors reported by the PC (WHEA)", () => Events.Format(Events.Read("System", Events.From("Microsoft-Windows-WHEA-Logger"), 30, 8)))
        .Add("Graphics driver resets", () => Events.Format(Events.Read("System", Events.From("Display", 4101), 30, 8)))
        .Add("Programs that crashed or froze", () => Sections.Lines(
            Events.Read("Application", $"({Events.From("Application Error", 1000)}) or ({Events.From("Application Hang", 1002)})", 30, 200)
                .GroupBy(e => (App: e.Values.FirstOrDefault() ?? "unknown", e.Id))
                .OrderByDescending(g => g.Count()).Take(10)
                .Select(g => $"{g.Key.App}: {(g.Key.Id == 1000 ? "crashed" : "froze")} {g.Count()}x, last {g.First().When:yyyy-MM-dd}{(g.Key.Id == 1000 && g.First().Values.Count > 3 ? $", in {g.First().Values[3]}" : "")}")))
        .Add("Saved crash files", () =>
        {
            var folder = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump"));
            return folder.Exists ? Sections.Lines(folder.EnumerateFiles("*.dmp").OrderByDescending(f => f.LastWriteTime).Take(8).Select(f => f.Name)) : "none";
        });
}

internal sealed class PerformanceCheck() : PcCheck("performance", "Seeing what's keeping your PC busy",
    "Memory use, the programs using the most processor time and memory right now, and the power plan. Use when the PC is slow.")
{
    protected override async Task ReadAsync(Sections s, CancellationToken ct)
    {
        var before = Snapshot();
        await Task.Delay(3000, ct);
        var after = Snapshot();
        s.Add("Memory", () => Sections.Lines(Wmi.Query("SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem")
                .Select(o => $"{Wmi.Size(o.Num("FreePhysicalMemory") * 1024)} free of {Wmi.Size(o.Num("TotalVisibleMemorySize") * 1024)}")))
            .Add("Busiest programs (share of the whole processor, over 3 seconds)", () => Sections.Lines(after
                .Where(a => before.ContainsKey(a.Key))
                .Select(a => (a.Value.Name, Share: (a.Value.Cpu - before[a.Key].Cpu).TotalSeconds / 3 / Environment.ProcessorCount * 100))
                .GroupBy(a => a.Name).Select(g => (Name: g.Key, Share: g.Sum(a => a.Share)))
                .Where(a => a.Share >= 1).OrderByDescending(a => a.Share).Take(8).Select(a => $"{a.Name}: {a.Share:0}%")))
            .Add("Programs using the most memory", () => Sections.Lines(after.Values
                .GroupBy(a => a.Name).Select(g => (Name: g.Key, Memory: g.Sum(a => a.Memory)))
                .OrderByDescending(a => a.Memory).Take(8).Select(a => $"{a.Name}: {Wmi.Size(a.Memory)}")))
            .Add("Power plan", () => Sections.Lines(Wmi.Query("SELECT ElementName FROM Win32_PowerPlan WHERE IsActive = TRUE", @"root\cimv2\power")
                .Select(o => o.Str("ElementName"))));
    }

    private static Dictionary<int, (string Name, TimeSpan Cpu, long Memory)> Snapshot()
    {
        var found = new Dictionary<int, (string, TimeSpan, long)>();
        foreach (var p in System.Diagnostics.Process.GetProcesses())
        {
            using (p)
            {
                // Protected processes, and ones that have just closed, can't be read.
                try { if (p.Id != 0) found[p.Id] = (p.ProcessName, p.TotalProcessorTime, p.WorkingSet64); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        }
        return found;
    }
}
