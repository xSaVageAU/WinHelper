using System.Diagnostics;
using System.ServiceProcess;
using WinHelper.Core;

namespace WinHelper.App.Pc.Fixes;

internal abstract class PcFix(string id, string title, string whatItDoes, string howLong, string aiDescription) : IFix
{
    public string Id => id;
    public string Title => title;
    public string WhatItDoes => whatItDoes;
    public string HowLong => howLong;
    public string AiDescription => aiDescription;
    public virtual bool CanUndo => false;

    public async Task<string?> WhyNotAsync(CancellationToken ct)
    {
        try { return await Task.Run(WhyNot, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return $"The app couldn't tell whether it is safe ({e.Message})."; }
    }

    public async Task<FixResult> RunAsync(IProgress<string> progress)
    {
        // Things may have changed since the fix was suggested.
        if (await WhyNotAsync(default) is { } reason) return new FixResult(false, reason);
        return await GuardAsync(() => DoAsync(progress));
    }

    public Task<FixResult> UndoAsync() => GuardAsync(DoUndoAsync);

    protected virtual string? WhyNot() => null;
    protected abstract Task<FixResult> DoAsync(IProgress<string> progress);
    protected virtual Task<FixResult> DoUndoAsync() => throw new NotSupportedException();

    private static async Task<FixResult> GuardAsync(Func<Task<FixResult>> work)
    {
        try { return await Task.Run(work); }
        catch (Exception e) { return new FixResult(false, "Something got in the way, so it didn't finish.", e.Message); }
    }

    /// <summary>Changing update files while Windows is installing could break it.</summary>
    protected static string? IfWindowsIsInstalling() =>
        UpdateInstallerIsBusy() || ServicingIsWorking() ? "Windows is busy installing something right now. Leave it on and try again in an hour." : null;

    private static bool UpdateInstallerIsBusy()
    {
        dynamic session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session", throwOnError: true)!)!;
        return session.CreateUpdateInstaller().IsBusy;
    }

    /// <summary>
    /// TiWorker does the installing, but it also sits idle for minutes after anything asks it a question, including
    /// this app's own checks. So what counts is whether it is using the processor, not whether it is there.
    /// </summary>
    private static bool ServicingIsWorking()
    {
        var before = Time();
        if (before is null) return false;
        Thread.Sleep(2000);
        return Time() is { } after && after - before > TimeSpan.FromMilliseconds(200);

        static TimeSpan? Time()
        {
            TimeSpan? total = null;
            foreach (var worker in Process.GetProcessesByName("TiWorker"))
            {
                using (worker)
                {
                    try { total = (total ?? TimeSpan.Zero) + worker.TotalProcessorTime; }
                    catch (InvalidOperationException) { } // It closed while we were looking.
                }
            }
            return total;
        }
    }
}

internal static class Services
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(45);

    public static void Stop(string name)
    {
        using var service = new ServiceController(name);
        if (service.Status == ServiceControllerStatus.Stopped) return;
        if (service.Status != ServiceControllerStatus.StopPending) service.Stop(stopDependentServices: true);
        service.WaitForStatus(ServiceControllerStatus.Stopped, Wait);
    }

    public static void Start(string name)
    {
        using var service = new ServiceController(name);
        if (service.Status == ServiceControllerStatus.Running) return;
        if (service.Status != ServiceControllerStatus.StartPending) service.Start();
        service.WaitForStatus(ServiceControllerStatus.Running, Wait);
    }
}
