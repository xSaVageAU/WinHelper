using System.Management;

namespace WinHelper.App.Pc;

internal static class Wmi
{
    public const string Cim = @"root\cimv2";
    public const string Storage = @"root\Microsoft\Windows\Storage";

    public static List<ManagementObject> Query(string query, string scope = Cim)
    {
        using var searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(query),
            new EnumerationOptions { Timeout = TimeSpan.FromSeconds(45) });
        return [.. searcher.Get().Cast<ManagementObject>()];
    }

    public static string Str(this ManagementBaseObject o, string name) => o[name]?.ToString()?.Trim() ?? "";
    public static long Num(this ManagementBaseObject o, string name) => o[name] is { } v ? Convert.ToInt64(v) : 0;

    public static string Date(this ManagementBaseObject o, string name) =>
        o[name] is string s && s.Length >= 8 ? $"{s[..4]}-{s[4..6]}-{s[6..8]}" : "unknown date";

    public static string Size(long bytes) => bytes >= 1L << 30
        ? FormattableString.Invariant($"{bytes / (double)(1L << 30):0.#} GB")
        : FormattableString.Invariant($"{bytes / (double)(1L << 20):0.#} MB");
}
