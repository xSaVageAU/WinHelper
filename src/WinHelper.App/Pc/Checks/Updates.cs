using System.IO;
using System.ServiceProcess;
using Microsoft.Win32;
using WinHelper.Core.Analysis;

namespace WinHelper.App.Pc.Checks;

internal sealed class UpdateHistoryCheck() : PcCheck("update_history", "Looking at your Windows updates",
    "Which Windows updates worked or failed, how often, with error codes explained. Also whether a restart is waiting, updates are paused or update services are switched off. Start here for any update problem.")
{
    protected override void Read(Sections s) => s
        .Add("Update history", () => UpdateHistory.Summarise(ReadHistory()))
        .Add("Install failures in the event log, last 90 days", () => Events.Format(
            Events.Read("System", Events.From("Microsoft-Windows-WindowsUpdateClient", 20, 25, 31), 90, 10)))
        .Add("Servicing failures in the event log, last 90 days", () => Events.Format(
            Events.Read("Setup", "Level=1 or Level=2 or Level=3", 90, 10)))
        .Add("State", () => Sections.Lines(State()))
        .Add("Update services", () => Sections.Lines(Services()));

    private static List<UpdateAttempt> ReadHistory()
    {
        var type = Type.GetTypeFromProgID("Microsoft.Update.Session", throwOnError: true)!;
        dynamic session = Activator.CreateInstance(type)!;
        dynamic searcher = session.CreateUpdateSearcher();
        int count = searcher.GetTotalHistoryCount();
        var attempts = new List<UpdateAttempt>();
        if (count == 0) return attempts;
        foreach (dynamic entry in searcher.QueryHistory(0, Math.Min(count, 300)))
        {
            // Result: 2 worked, 3 worked with errors. Operation: 2 uninstall.
            int result = (int)entry.ResultCode, operation = (int)entry.Operation;
            attempts.Add(new UpdateAttempt((DateTime)entry.Date, (string?)entry.Title ?? "(no name)", result is 2 or 3, (int)entry.HResult, operation == 2));
        }
        return attempts;
    }

    private static IEnumerable<string> State()
    {
        yield return "Restart waiting to finish updates: " + (
            Exists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending") ||
            Exists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired") ? "yes" : "no");

        using (var settings = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings"))
            yield return $"Updates paused until: {settings?.GetValue("PauseUpdatesExpiryTime") ?? "not paused"}";

        // "Debloat" scripts and tuning tools often leave policies here that break updates.
        foreach (var path in new[] { @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU" })
        {
            using var policy = Registry.LocalMachine.OpenSubKey(path);
            foreach (var name in policy?.GetValueNames() ?? [])
                yield return $"Update policy set (not normal on a home PC): {name} = {policy!.GetValue(name)}";
        }
    }

    private static bool Exists(string path)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path);
        return key is not null;
    }

    private static IEnumerable<string> Services()
    {
        foreach (var name in new[] { "wuauserv", "bits", "cryptsvc", "TrustedInstaller", "UsoSvc", "WaaSMedicSvc" })
        {
            string state;
            try
            {
                using var service = new ServiceController(name);
                state = service.StartType == ServiceStartMode.Disabled ? "DISABLED (not normal)" : $"ok ({service.StartType}, {service.Status})";
            }
            catch (InvalidOperationException) { state = "MISSING"; }
            yield return $"{name}: {state}";
        }
    }
}

internal sealed class UpdateLogsCheck() : PcCheck("update_logs", "Finding out why updates failed",
    "Reads Windows' own servicing and setup logs for the reason an update failed or was undone, and asks Windows whether its system files are marked as damaged. Use when update_history shows failures. Can take a minute.")
{
    private const long MaxRead = 80L << 20;
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static readonly string Drive = Path.GetPathRoot(Windows)!;

    protected override async Task ReadAsync(Sections s, CancellationToken ct)
    {
        s.Add("Servicing log (CBS)", () => ScanServicingLogs(ct));
        foreach (var (name, path) in new[]
        {
            ("Setup errors", Path.Combine(Windows, @"Panther\setuperr.log")),
            ("Feature update errors", Path.Combine(Drive, @"$WINDOWS.~BT\Sources\Panther\setuperr.log")),
            ("Feature update rollback errors", Path.Combine(Drive, @"$WINDOWS.~BT\Sources\Rollback\setuperr.log")),
            ("SetupDiag result", Path.Combine(Windows, @"Logs\SetupDiag\SetupDiagResults.xml")),
        })
        {
            if (File.Exists(path)) s.Add($"{name}, written {File.GetLastWriteTime(path):yyyy-MM-dd}", () => Tail(path));
        }

        var health = "";
        try
        {
            var result = await Command.RunAsync("dism.exe", "/Online /English /Cleanup-Image /CheckHealth", ct: ct);
            health = string.Join("\n", result.Output.Split('\n').TakeLast(2));
        }
        catch (Exception e) when (e is not OperationCanceledException) { health = $"(could not be read: {e.Message})"; }
        s.Add("Windows' own view of its system files", () => health);
    }

    private static string ScanServicingLogs(CancellationToken ct)
    {
        var folder = new DirectoryInfo(Path.Combine(Windows, @"Logs\CBS"));
        var files = folder.EnumerateFiles("*.log").Where(f => f.Name.StartsWith("Cbs", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.LastWriteTimeUtc).Take(3).Reverse().ToList();
        var scanner = new UpdateLogScanner();
        foreach (var file in files)
        {
            using var stream = OpenShared(file.FullName);
            if (stream.Length > MaxRead) stream.Seek(-MaxRead, SeekOrigin.End);
            using var reader = new StreamReader(stream);
            scanner.Scan(reader, ct);
        }
        var older = folder.EnumerateFiles("*.cab").Count();
        return scanner.Summarise() + (older > 0 ? $"\n({older} older compressed logs were not read)" : "");
    }

    private static string Tail(string path)
    {
        using var stream = OpenShared(path);
        if (stream.Length > 200_000) stream.Seek(-200_000, SeekOrigin.End);
        using var reader = new StreamReader(stream);
        return string.Join("\n", reader.ReadToEnd().Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(12)
            .Select(l => l.Length <= 300 ? l : l[..300] + "..."));
    }

    private static FileStream OpenShared(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}
