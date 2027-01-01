using System.IO;
using System.Runtime.InteropServices;

namespace WinHelper.App.Pc;

/// <summary>The small hidden partition the PC starts from. Updates that replace startup files need free space on it.</summary>
internal sealed record BootPartition(long Size, long Free, string Path)
{
    /// <summary>Microsoft's known issue is about 10 MB or less; a little extra allows for how each tool counts.</summary>
    public const long TightSpace = 15L << 20;

    public bool IsTight => Free <= TightSpace;

    /// <summary>Null when there isn't one (older BIOS-style installs) or it can't be read.</summary>
    public static BootPartition? Find()
    {
        const string efiType = "{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}";
        var partition = Wmi.Query("SELECT * FROM MSFT_Partition", Wmi.Storage)
            .Where(p => p.Str("GptType").Equals(efiType, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p["IsSystem"] is true)
            .FirstOrDefault();
        var path = (partition?["AccessPaths"] as string[])?.FirstOrDefault(p => p.StartsWith(@"\\?\Volume", StringComparison.OrdinalIgnoreCase));
        if (path is null) return null;
        return GetDiskFreeSpaceEx(path, out _, out var size, out var free) ? new BootPartition(size, free, path) : null;
    }

    /// <summary>Who is using the space, e.g. "Microsoft 27 MB".</summary>
    public IEnumerable<string> Contents()
    {
        var efi = new DirectoryInfo(System.IO.Path.Combine(Path, "EFI"));
        return efi.EnumerateDirectories().Select(d =>
            $"{d.Name} {Wmi.Size(d.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length))}");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string path, out long available, out long total, out long free);
}
