using System.IO;
using System.Management;

namespace WinHelper.App.Pc.Checks;

internal sealed class StorageCheck() : PcCheck("storage", "Checking how much space is left",
    "Free space on each drive and on the hidden EFI boot partition, and the partition layout. A nearly full boot partition makes updates fail during restart.")
{
    protected override void Read(Sections s) => s
        .Add("Drives", () => Sections.Lines(DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true })
            .Select(d => $"{d.Name} {Wmi.Size(d.AvailableFreeSpace)} free of {Wmi.Size(d.TotalSize)} ({d.DriveFormat})")))
        .Add("EFI boot partition", () =>
        {
            if (BootPartition.Find() is not { } boot) return "Not found. Normal on older BIOS-style installs.";
            string contents;
            try { contents = string.Join(", ", boot.Contents()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { contents = "could not be listed"; }
            return $"{Wmi.Size(boot.Free)} free of {Wmi.Size(boot.Size)}{(boot.IsTight ? " - TOO FULL, updates can fail because of this" : " - enough space")}. Used by: {contents}";
        })
        .Add("Partitions", () => Sections.Lines(Wmi.Query("SELECT * FROM MSFT_Partition", Wmi.Storage)
            .OrderBy(p => p.Num("DiskNumber")).ThenBy(p => p.Num("Offset"))
            .Select(p => $"Disk {p.Num("DiskNumber")}: {KindOf(p)} {Wmi.Size(p.Num("Size"))}")));

    private static string KindOf(ManagementObject p) => p.Str("GptType").ToLowerInvariant() switch
    {
        "{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}" => "EFI boot",
        "{de94bba4-06d1-4d40-a16a-bfd50179d6ac}" => "recovery",
        "{e3c9e316-0b5c-4db8-817d-f92df00215ae}" => "reserved",
        _ => p["DriveLetter"] is char c && char.IsLetter(c) ? $"{c}:" : "other",
    };
}

internal sealed class DriveHealthCheck() : PcCheck("drive_health", "Checking your drives are healthy",
    "Health, wear, temperature and read errors of each physical drive, plus drive and file system errors from the last 60 days. Use for freezes, crashes, slowness or repeated update failures.")
{
    protected override void Read(Sections s) => s
        .Add("Drives", () => Sections.Lines(Wmi.Query("SELECT * FROM MSFT_PhysicalDisk", Wmi.Storage).Select(Describe)))
        .Add("Drive errors, last 60 days", () =>
        {
            var errors = Events.Read("System",
                $"({Events.From("disk", 7, 11, 51, 52, 153, 154)}) or (Provider[@Name='Ntfs' or @Name='Microsoft-Windows-Ntfs'] and (EventID=55 or EventID=98 or EventID=137) and (Level=1 or Level=2 or Level=3)) or ((EventID=129) and Level=3)", 60, 200);
            return errors.Count == 0 ? "none" : $"{errors.Count}{(errors.Count == 200 ? " or more" : "")} in total. Latest:\n{Events.Format(errors.Take(8))}";
        });

    private static string Describe(ManagementObject disk)
    {
        var media = disk.Num("MediaType") switch { 3 => "hard disk", 4 => "SSD", _ => "drive" };
        var health = disk.Num("HealthStatus") switch { 0 => "healthy", 1 => "WARNING", 2 => "UNHEALTHY", _ => "health unknown" };
        var text = $"{disk.Str("FriendlyName")} ({media}, {Wmi.Size(disk.Num("Size"))}): {health}";
        try
        {
            foreach (var c in disk.GetRelated("MSFT_StorageReliabilityCounter").Cast<ManagementObject>())
                text += $", wear {c.Num("Wear")}%, {c.Num("Temperature")} C, {c.Num("PowerOnHours")} hours on, {c.Num("ReadErrorsUncorrected")} unfixable read errors";
        }
        catch (ManagementException) { text += ", no wear details available"; }
        return text;
    }
}
