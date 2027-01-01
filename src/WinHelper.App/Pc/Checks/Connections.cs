using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using Microsoft.Win32;

namespace WinHelper.App.Pc.Checks;

internal sealed class NetworkCheck() : PcCheck("network", "Testing your internet connection",
    "Connected network adapters, and whether the router, the internet, website name lookup and Microsoft's connection test respond, with delay and lost packets. Use for internet trouble.")
{
    protected override async Task ReadAsync(Sections s, CancellationToken ct)
    {
        var adapters = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) && n.OperationalStatus == OperationalStatus.Up
                // Windows lists its own filters as extra adapters, e.g. "...-QoS Packet Scheduler-0000".
                && !n.Description.EndsWith("-0000", StringComparison.Ordinal)).ToList();
        s.Add("Connected adapters", () => Sections.Lines(adapters.Select(a => $"{a.Description} ({a.NetworkInterfaceType}, {a.Speed / 1_000_000} Mbps)")));

        var router = adapters.SelectMany(a => a.GetIPProperties().GatewayAddresses).Select(g => g.Address)
            .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
        var routerTest = router is null ? Task.FromResult("NOT FOUND") : PingAsync(router, ct);
        var internetTest = PingAsync(IPAddress.Parse("1.1.1.1"), ct);
        var tests = new List<string>
        {
            "Router: " + await routerTest,
            "Internet: " + await internetTest,
            "Website name lookup: " + await TryAsync(async () => (await Dns.GetHostAddressesAsync("www.microsoft.com", ct)).Length > 0),
            "Microsoft connection test: " + await TryAsync(async () =>
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                return (await http.GetStringAsync("http://www.msftconnecttest.com/connecttest.txt", ct)).Contains("Microsoft Connect Test");
            }),
        };
        s.Add("Tests", () => Sections.Lines(tests))
            .Add("Proxy", () =>
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
                return key?.GetValue("ProxyEnable") is 1 ? "ON (unusual on a home PC)" : "off";
            });
    }

    private static async Task<string> PingAsync(IPAddress address, CancellationToken ct)
    {
        const int tries = 8;
        var times = new List<long>();
        using var ping = new Ping();
        for (var i = 0; i < tries; i++)
        {
            try
            {
                var reply = await ping.SendPingAsync(address, TimeSpan.FromSeconds(1.5), cancellationToken: ct);
                if (reply.Status == IPStatus.Success) times.Add(reply.RoundtripTime);
            }
            catch (PingException) { }
        }
        return times.Count == 0 ? "no reply (some networks block this test)" : $"{times.Average():0} ms on average, slowest {times.Max()} ms, {tries - times.Count} of {tries} lost";
    }

    private static async Task<string> TryAsync(Func<Task<bool>> test)
    {
        try { return await test() ? "works" : "FAILED (unexpected answer)"; }
        catch (Exception e) when (e is HttpRequestException or System.Net.Sockets.SocketException or TaskCanceledException) { return $"FAILED ({e.Message})"; }
    }
}

internal sealed class SoundCheck() : PcCheck("sound", "Checking your sound",
    "Sound devices, the speaker and microphone outputs Windows can see, and whether the sound services are running. Use for sound or microphone problems.")
{
    protected override void Read(Sections s) => s
        .Add("Sound hardware", () => Sections.Lines(Wmi.Query("SELECT Name, Status FROM Win32_SoundDevice").Select(o => $"{o.Str("Name")}: {o.Str("Status")}")))
        .Add("Speakers and microphones", () => Sections.Lines(Wmi.Query("SELECT Name, Status FROM Win32_PnPEntity WHERE PNPClass = 'AudioEndpoint'").Select(o => $"{o.Str("Name")}: {o.Str("Status")}")))
        .Add("Sound services", () => Sections.Lines(new[] { "Audiosrv", "AudioEndpointBuilder" }.Select(name =>
        {
            using var service = new ServiceController(name);
            return $"{name}: {service.Status}";
        })));
}
