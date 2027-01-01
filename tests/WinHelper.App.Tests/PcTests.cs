using System.Diagnostics;
using System.IO;
using WinHelper.App.Pc;
using WinHelper.App.Pc.Fixes;
using Xunit.Abstractions;

namespace WinHelper.App.Tests;

/// <summary>Skips on a normal PC: these tests really change Windows settings, which is only fine on a throwaway build machine.</summary>
public sealed class BuildMachineFactAttribute : FactAttribute
{
    public BuildMachineFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") Skip = "Changes Windows settings, so it only runs on the build machine.";
    }
}

[Collection("pc")]
public class PcTests(ITestOutputHelper output)
{
    public static TheoryData<string> CheckIds => [.. Toolbox.Checks.Select(c => c.Id)];

    [Theory, MemberData(nameof(CheckIds))]
    public async Task Check_reads_this_pc(string id)
    {
        var timer = Stopwatch.StartNew();
        var text = await Toolbox.Checks.Single(c => c.Id == id).RunAsync(default);
        output.WriteLine($"{id}: {timer.Elapsed.TotalSeconds:0.0}s, {text.Length} characters\n{text}");
        Save($"{id}.txt", text);

        // The build machine is a server, which has no security centre to ask.
        var unreadable = text.Split("## ").Where(s => s.Contains("could not be read") && !s.StartsWith("Security software")).ToList();
        Assert.Empty(unreadable);
        Assert.InRange(text.Length, 20, 9000);
    }

    [Fact]
    public async Task Boot_partition_setting_is_refused_when_there_is_space()
    {
        var reason = await new AllowTightBootPartition().WhyNotAsync(default);
        Assert.NotNull(reason);
        Assert.DoesNotContain("couldn't tell", reason);
        output.WriteLine(reason);
    }

    [Fact]
    public void Old_temp_files_go_but_new_and_linked_ones_stay()
    {
        var root = Directory.CreateTempSubdirectory("winhelper-test").FullName;
        var temp = Directory.CreateDirectory(Path.Combine(root, "temp")).FullName;
        var outside = Directory.CreateDirectory(Path.Combine(root, "documents")).FullName;
        string Make(string folder, string name, int daysOld)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllText(path, "x");
            File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-daysOld));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-daysOld));
            return path;
        }
        var (old, recent, precious) = (Make(temp, "old", 30), Make(temp, "recent", 1), Make(outside, "precious", 30));
        using (var link = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(temp, "link")}\" \"{outside}\"") { CreateNoWindow = true })!) link.WaitForExit();
        Assert.True(File.Exists(Path.Combine(temp, "link", "precious")));

        FreeUpSpace.DeleteOldFiles(temp);

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(precious));
    }

    [BuildMachineFact]
    public async Task Update_files_are_put_aside_and_services_come_back()
    {
        var fix = new ResetUpdateDownloads();
        var result = await fix.RunAsync(new Progress<string>());
        output.WriteLine(result.ToString());
        Assert.True(result.Worked, result.ToString());
        Assert.True(Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SoftwareDistribution.winhelper-old")));
        using var crypto = new System.ServiceProcess.ServiceController("cryptsvc");
        Assert.Equal(System.ServiceProcess.ServiceControllerStatus.Running, crypto.Status);
        // Running it again has to replace the folder it left last time.
        result = await fix.RunAsync(new Progress<string>());
        Assert.True(result.Worked, result.ToString());
    }

    [BuildMachineFact, Trait("Speed", "Slow")]
    public async Task Windows_files_can_be_repaired()
    {
        var steps = new List<string>();
        var result = await new RepairWindowsFiles().RunAsync(new SyncProgress(steps));
        output.WriteLine($"{result}\n{string.Join("\n", steps.Distinct())}");
        Assert.True(result.Worked, result.ToString());
        Assert.Contains(steps, s => s.StartsWith("Step 1") && s.Contains('%'));
        Assert.Contains(steps, s => s.StartsWith("Step 2") && s.Contains('%'));
    }

    private sealed class SyncProgress(List<string> steps) : IProgress<string>
    {
        public void Report(string value) => steps.Add(value);
    }

    internal static void Save(string name, string text)
    {
        if (Environment.GetEnvironmentVariable("WINHELPER_TEST_OUTPUT") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name), text);
    }
}
