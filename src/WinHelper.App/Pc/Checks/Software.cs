using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace WinHelper.App.Pc.Checks;

internal sealed class DevicesCheck() : PcCheck("devices", "Checking your devices and drivers",
    "Devices Windows reports a problem with, and low-level drivers from other companies that are running (security software, anti-cheat, RGB and tuning tools).")
{
    protected override void Read(Sections s) => s
        .Add("Devices with a problem", () => Sections.Lines(Wmi.Query("SELECT Name, ConfigManagerErrorCode, Manufacturer FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0")
            .Take(15).Select(o => $"{o.Str("Name")} ({o.Str("Manufacturer")}), problem code {o.Num("ConfigManagerErrorCode")}")))
        .Add("Running drivers not made by Microsoft", () => Sections.Lines(Wmi.Query("SELECT Name, PathName FROM Win32_SystemDriver WHERE State = 'Running'")
            .Select(o => (Name: o.Str("Name"), Info: Version(o.Str("PathName"))))
            .Where(d => d.Info is { } v && v.CompanyName?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) != true)
            .Select(d => $"{d.Name}: {d.Info!.FileDescription ?? "no description"} ({d.Info.CompanyName ?? "unknown company"}, {d.Info.FileVersion})").Take(50)));

    private static FileVersionInfo? Version(string path)
    {
        path = path.Replace(@"\SystemRoot", Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase).Replace(@"\??\", "");
        return File.Exists(path) ? FileVersionInfo.GetVersionInfo(path) : null;
    }
}

internal sealed class SoftwareCheck() : PcCheck("software", "Looking at what's installed",
    "Security software, programs that start with the PC, and programs installed in the last 90 days. Use when something started after an install, or security software might be interfering.")
{
    protected override void Read(Sections s) => s
        .Add("Security software", () => Sections.Lines(Wmi.Query("SELECT displayName FROM AntiVirusProduct", @"root\SecurityCenter2").Select(o => o.Str("displayName")).Distinct()))
        .Add("Starts with the PC", () => Sections.Lines(Wmi.Query("SELECT Name FROM Win32_StartupCommand").Select(o => o.Str("Name")).Distinct().Take(40)))
        .Add("Installed or updated in the last 90 days", () => Sections.Lines(Installed()
            .Where(p => p.Date is { } d && d >= DateTime.Today.AddDays(-90)).OrderByDescending(p => p.Date).Take(30).Select(p => $"{p.Date:yyyy-MM-dd} {p.Name}")));

    private static IEnumerable<(string Name, DateTime? Date)> Installed()
    {
        const string path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(path);
                foreach (var id in key?.GetSubKeyNames() ?? [])
                {
                    using var app = key!.OpenSubKey(id);
                    if (app?.GetValue("DisplayName") is not string name || name.Length == 0) continue;
                    yield return (name, DateTime.TryParseExact(app.GetValue("InstallDate")?.ToString(), "yyyyMMdd", null, default, out var d) ? d : null);
                }
            }
    }
}
