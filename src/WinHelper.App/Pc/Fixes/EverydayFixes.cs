using System.IO;
using WinHelper.Core;

namespace WinHelper.App.Pc.Fixes;

internal sealed class FreeUpSpace() : PcFix("free_up_space", "Clear out leftover files",
    "Deletes temporary files more than a week old that programs left behind, and old copies of Windows updates. It doesn't touch your documents, downloads, games or Recycle Bin. This can't be undone.",
    "5 to 20 minutes",
    "Deletes temporary files older than 7 days and superseded update files. For a C: drive that is low on space. Does not free space on the EFI boot partition.")
{
    protected override string? WhyNot() => IfWindowsIsInstalling();

    protected override async Task<FixResult> DoAsync(IProgress<string> progress)
    {
        var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        var before = drive.AvailableFreeSpace;
        progress.Report("Clearing out leftover files");
        DeleteOldFiles(Path.GetTempPath());
        DeleteOldFiles(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"));

        progress.Report("Clearing out old update files");
        var dism = await Command.RunAsync("dism.exe", "/Online /English /Cleanup-Image /StartComponentCleanup");
        var freed = Math.Max(0, drive.AvailableFreeSpace - before);
        return new FixResult(true, $"Freed up {Wmi.Size(freed)}. You now have {Wmi.Size(drive.AvailableFreeSpace)} free.", $"DISM clean-up exit code {dism.ExitCode}.");
    }

    internal static void DeleteOldFiles(string folder)
    {
        // Links are skipped, so this can never follow one out of the temp folder.
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
        {
            try
            {
                if (file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-7) && file.CreationTimeUtc < DateTime.UtcNow.AddDays(-7)) file.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}

internal sealed class RestartSound() : PcFix("restart_sound", "Restart the sound",
    "Turns the sound part of Windows off and on again. Sound will cut out for a moment.",
    "A few seconds",
    "Restarts the Windows audio services. For sound that has stopped although the devices look fine.")
{
    protected override Task<FixResult> DoAsync(IProgress<string> progress)
    {
        progress.Report("Turning the sound off and on again");
        try { Services.Stop("AudioEndpointBuilder"); }
        finally
        {
            Services.Start("AudioEndpointBuilder");
            Services.Start("Audiosrv");
        }
        return Task.FromResult(new FixResult(true, "The sound has been restarted. Try playing something."));
    }
}

internal sealed class RefreshInternet() : PcFix("refresh_internet", "Refresh the internet connection",
    "Makes the PC forget old website addresses and reconnect to your router. The internet will drop for a few seconds.",
    "Under a minute",
    "Flushes DNS, then releases and renews the IP address. For a PC that is connected but can't load websites, when other devices work.")
{
    protected override async Task<FixResult> DoAsync(IProgress<string> progress)
    {
        progress.Report("Reconnecting to your router");
        var details = new List<string>();
        foreach (var arguments in new[] { "/flushdns", "/release", "/renew" })
            details.Add($"ipconfig {arguments}: exit code {(await Command.RunAsync("ipconfig.exe", arguments)).ExitCode}");
        return new FixResult(true, "The connection has been refreshed. Try a website now.", string.Join("\n", details));
    }
}
