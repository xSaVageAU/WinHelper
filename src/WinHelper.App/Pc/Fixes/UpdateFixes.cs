using System.Globalization;
using System.IO;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using WinHelper.Core;

namespace WinHelper.App.Pc.Fixes;

internal sealed partial class RepairWindowsFiles() : PcFix("repair_windows_files", "Repair Windows' own files",
    "Windows checks its own files and replaces any that are damaged. Your photos, games and documents aren't touched. Keep the PC on and plugged in until it's done.",
    "10 to 45 minutes",
    "Runs DISM RestoreHealth, then SFC. For damaged system files or a damaged component store, including repeated update failures where the logs show damage. Needs internet.")
{
    protected override string? WhyNot() => IfWindowsIsInstalling();

    protected override async Task<FixResult> DoAsync(IProgress<string> progress)
    {
        progress.Report("Step 1 of 2: getting fresh copies of Windows files");
        var dism = await Command.RunAsync("dism.exe", "/Online /English /Cleanup-Image /RestoreHealth", line =>
        {
            if (Percent().Match(line) is { Success: true } m) progress.Report($"Step 1 of 2: getting fresh copies of Windows files ({m.Groups[1].Value}%)");
        });

        progress.Report("Step 2 of 2: replacing anything damaged");
        // SFC writes UTF-16 when its output is redirected.
        var sfc = await Command.RunAsync("sfc.exe", "/scannow", line =>
        {
            if (Percent().Match(line) is { Success: true } m) progress.Report($"Step 2 of 2: replacing anything damaged ({m.Groups[1].Value}%)");
        }, Encoding.Unicode);

        var details = $"DISM exit code {dism.ExitCode}: {Last(dism.Output)}\nSFC exit code {sfc.ExitCode}: {Last(sfc.Output)}";
        // 3010 means it worked and needs a restart.
        if (dism.ExitCode is not (0 or 3010)) return new FixResult(false, "Windows couldn't repair its files by itself.", details);
        if (sfc.ExitCode != 0) return new FixResult(false, "The repair ran, but Windows said some files may still be damaged.", details, RestartNeeded: true);
        return new FixResult(true, "Windows has checked its files and repaired what it could. Restart the PC before trying again.", details, RestartNeeded: true);
    }

    private static string Last(string output) => string.Join(" ", output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.Contains('%')).TakeLast(3));

    [GeneratedRegex(@"(\d{1,3})(?:\.\d+)?\s?%")]
    private static partial Regex Percent();
}

internal sealed class ResetUpdateDownloads() : PcFix("reset_update_downloads", "Clear out the stuck update",
    "Puts away the half-finished update files so Windows downloads a fresh copy. Your own files aren't touched. The list of past updates in Settings will look empty afterwards, which is normal.",
    "About 2 minutes",
    "Renames the SoftwareDistribution and catroot2 folders so updates are downloaded again. For corrupt or stuck downloads. Does not help when the update downloads fine but fails during the restart for another reason. Clears the visible update history, so read update_history first.")
{
    private static readonly string[] Names = ["wuauserv", "bits", "cryptsvc"];

    protected override string? WhyNot() => IfWindowsIsInstalling();

    protected override Task<FixResult> DoAsync(IProgress<string> progress)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        progress.Report("Pausing Windows Update");
        var wasRunning = Names.Where(n => { using var s = new ServiceController(n); return s.Status == ServiceControllerStatus.Running; }).ToList();
        try
        {
            foreach (var name in Names) Services.Stop(name);
            progress.Report("Putting away the old update files");
            SetAside(Path.Combine(windows, "SoftwareDistribution"));
            SetAside(Path.Combine(windows, @"System32\catroot2"));
        }
        finally
        {
            progress.Report("Starting Windows Update again");
            foreach (var name in wasRunning.AsEnumerable().Reverse()) Services.Start(name);
        }
        return Task.FromResult(new FixResult(true, "The old update files are out of the way. Restart the PC, then Windows will download a fresh copy.",
            "SoftwareDistribution and catroot2 were renamed with .winhelper-old on the end.", RestartNeeded: true));
    }

    private static void SetAside(string folder)
    {
        if (!Directory.Exists(folder)) return;
        var old = folder + ".winhelper-old";
        if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
        // Windows can hold on to these folders for a moment after the services stop.
        for (var attempt = 1; ; attempt++)
        {
            try { Directory.Move(folder, old); return; }
            catch (IOException) when (attempt < 6) { Thread.Sleep(1500); }
        }
    }
}

internal sealed class PauseUpdates() : PcFix("pause_updates", "Pause updates for 2 weeks",
    "Stops Windows from starting new updates for 14 days, so it won't surprise you with a restart. They turn back on by themselves.",
    "A few seconds",
    "Pauses Windows updates for 14 days, like the button in Settings. Buys time while the cause is found; it is not a cure. Does not cancel an update that is already waiting for a restart, so check update_history for that first.")
{
    private const string Key = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
    private static readonly string[] Starts = ["PauseUpdatesStartTime", "PauseFeatureUpdatesStartTime", "PauseQualityUpdatesStartTime"];
    private static readonly string[] Ends = ["PauseUpdatesExpiryTime", "PauseFeatureUpdatesEndTime", "PauseQualityUpdatesEndTime"];

    public override bool CanUndo => true;

    protected override Task<FixResult> DoAsync(IProgress<string> progress)
    {
        var now = DateTime.UtcNow;
        using var key = Registry.LocalMachine.CreateSubKey(Key);
        foreach (var name in Starts) key.SetValue(name, Stamp(now), RegistryValueKind.String);
        foreach (var name in Ends) key.SetValue(name, Stamp(now.AddDays(14)), RegistryValueKind.String);
        return Task.FromResult(new FixResult(true, $"Updates are paused until {now.AddDays(14).ToLocalTime():d MMMM}."));
    }

    protected override Task<FixResult> DoUndoAsync()
    {
        using var key = Registry.LocalMachine.CreateSubKey(Key);
        foreach (var name in Starts.Concat(Ends)) key.DeleteValue(name, throwOnMissingValue: false);
        return Task.FromResult(new FixResult(true, "Updates are back on."));
    }

    private static string Stamp(DateTime utc) => utc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}

internal sealed class AllowTightBootPartition() : PcFix("allow_tight_boot_partition", "Let the update fit",
    "Updates need a little room on a small hidden part of your drive, and yours is nearly full. This changes one Windows setting so the update can use the space that's left. None of your files are touched, and it can be undone.",
    "A few seconds, then a restart",
    "Microsoft's published workaround for updates failing with 0x800F0922 when the EFI boot partition is nearly full (EspPaddingPercent = 0). Only available when the partition really is nearly full. Afterwards the person restarts and tries the update again.")
{
    private const string Key = @"SYSTEM\CurrentControlSet\Control\Bfsvc";
    private const string Value = "EspPaddingPercent";

    public override bool CanUndo => true;

    protected override string? WhyNot()
    {
        if (BootPartition.Find() is not { } boot) return "This PC has no readable EFI boot partition.";
        if (!boot.IsTight) return $"The boot partition has enough space ({Wmi.Size(boot.Free)} free), so this isn't the cause.";
        using var key = Registry.LocalMachine.OpenSubKey(Key);
        if (key?.GetValue(Value) is 0) return "This setting is already in place, so it needs a person to look at it.";
        return IfWindowsIsInstalling();
    }

    protected override Task<FixResult> DoAsync(IProgress<string> progress)
    {
        using var key = Registry.LocalMachine.CreateSubKey(Key);
        key.SetValue(Value, 0, RegistryValueKind.DWord);
        return Task.FromResult(new FixResult(true, "Done. Restart the PC, then let the update try again.", $@"Set HKLM\{Key}\{Value} to 0.", RestartNeeded: true));
    }

    protected override Task<FixResult> DoUndoAsync()
    {
        using var key = Registry.LocalMachine.OpenSubKey(Key, writable: true);
        key?.DeleteValue(Value, throwOnMissingValue: false);
        return Task.FromResult(new FixResult(true, "The setting is back to how it was."));
    }
}
