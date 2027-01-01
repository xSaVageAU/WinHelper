using WinHelper.App.Pc.Checks;
using WinHelper.App.Pc.Fixes;
using WinHelper.Core;

namespace WinHelper.App.Pc;

/// <summary>Everything the app can look at and everything it can change.</summary>
public static class Toolbox
{
    public static IReadOnlyList<ICheck> Checks { get; } =
    [
        new Overview(), new UpdateHistoryCheck(), new UpdateLogsCheck(), new StorageCheck(), new DriveHealthCheck(), new CrashesCheck(),
        new DevicesCheck(), new SoftwareCheck(), new PerformanceCheck(), new NetworkCheck(), new SoundCheck(),
    ];

    public static IReadOnlyList<IFix> Fixes { get; } =
    [
        new AllowTightBootPartition(), new RepairWindowsFiles(), new ResetUpdateDownloads(), new PauseUpdates(),
        new FreeUpSpace(), new RestartSound(), new RefreshInternet(),
    ];
}
