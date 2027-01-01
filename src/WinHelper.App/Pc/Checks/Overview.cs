using Microsoft.Win32;

namespace WinHelper.App.Pc.Checks;

internal sealed class Overview() : PcCheck("pc_overview", "Getting to know your PC",
    "Windows version, hardware (processor, memory, motherboard, BIOS date, graphics) and how long the PC has been on.")
{
    protected override void Read(Sections s) => s
        .Add("Windows", () =>
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")!;
            var build = int.Parse((string)key.GetValue("CurrentBuild")!);
            var name = (string)key.GetValue("ProductName")!;
            // Windows 11 still calls itself Windows 10 here.
            if (build >= 22000) name = name.Replace("Windows 10", "Windows 11");
            var installed = DateTimeOffset.FromUnixTimeSeconds(Convert.ToInt64(key.GetValue("InstallDate") ?? 0));
            return $"{name} {key.GetValue("DisplayVersion")}, build {build}.{key.GetValue("UBR")}, this version installed {installed:yyyy-MM-dd}";
        })
        .Add("Hardware", () => Sections.Lines(
        [
            .. Wmi.Query("SELECT Name FROM Win32_Processor").Select(o => "Processor: " + o.Str("Name")),
            .. Wmi.Query("SELECT Capacity, Speed, ConfiguredClockSpeed, PartNumber FROM Win32_PhysicalMemory")
                .Select(o => $"Memory stick: {Wmi.Size(o.Num("Capacity"))} {o.Str("PartNumber")}, rated {o.Num("Speed")}, running at {o.Num("ConfiguredClockSpeed")} MT/s"),
            .. Wmi.Query("SELECT Manufacturer, Product FROM Win32_BaseBoard").Select(o => $"Motherboard: {o.Str("Manufacturer")} {o.Str("Product")}"),
            .. Wmi.Query("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").Select(o => $"BIOS: {o.Str("SMBIOSBIOSVersion")}, {o.Date("ReleaseDate")}"),
            .. Wmi.Query("SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController")
                .Select(o => $"Graphics: {o.Str("Name")}, driver {o.Str("DriverVersion")} from {o.Date("DriverDate")}"),
        ]))
        .Add("On for", () => $"{TimeSpan.FromMilliseconds(Environment.TickCount64):d\\d\\ h\\h\\ m\\m} (Fast Startup means shutting down doesn't always reset this)");
}
