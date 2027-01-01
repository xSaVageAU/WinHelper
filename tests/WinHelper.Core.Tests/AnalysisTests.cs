using System.Net;
using System.Text.Json.Nodes;
using WinHelper.Core.Ai;
using WinHelper.Core.Analysis;

namespace WinHelper.Core.Tests;

public class AnalysisTests
{
    [Fact]
    public void Repeated_failures_of_one_update_are_grouped()
    {
        UpdateAttempt[] attempts =
        [
            new(new(2026, 11, 22), "2026-11 Cumulative Update for Windows 11 (KB5099999)", false, unchecked((int)0x800F0922)),
            new(new(2026, 12, 20), "2026-11 Cumulative Update for Windows 11 (KB5099999)", false, unchecked((int)0x800F0922)),
            new(new(2026, 12, 21), "Security Intelligence Update for Microsoft Defender Antivirus - KB2267602", false, 1),
            new(new(2026, 12, 1), "2026-11 .NET Update (KB5088888)", true, 0),
        ];
        var text = UpdateHistory.Summarise(attempts);
        Assert.Contains("failed 2x between 2026-11-22 and 2026-12-20, STILL FAILING", text);
        Assert.Contains("EFI boot partition is nearly full", text);
        Assert.DoesNotContain("KB2267602", text);
    }

    [Fact]
    public void An_update_that_later_worked_is_not_reported_as_failing()
    {
        var text = UpdateHistory.Summarise(
        [
            new(new(2026, 12, 1), "Update (KB5088888)", false, 5), new(new(2026, 12, 2), "Update (KB5088888)", true, 0),
        ]);
        Assert.Contains("the latest try SUCCEEDED", text);
    }

    [Fact]
    public void Log_scanner_finds_the_cause_and_drops_repeats()
    {
        var log = string.Join("\n",
        [
            "2026-12-20 22:01:00, Info                  CBS    Nothing interesting",
            .. Enumerable.Range(0, 500).Select(i => $"2026-12-20 22:02:{i % 60:00}, Error                 CSI    000{i} (F) Same thing again"),
            "2026-12-20 22:03:00, Info                  CBS    Failed to internally open package. [HRESULT = 0x800f0805 - CBS_E_INVALID_PACKAGE]",
            "2026-12-20 22:17:00, Info                  CBS    SpaceCheck: Insufficient free space",
            "2026-12-20 22:17:01, Error                 CBS    ServicingBootFiles failed. Error = 0x70",
        ]);
        var scanner = new UpdateLogScanner();
        scanner.Scan(new StringReader(log));
        var text = scanner.Summarise();

        Assert.Contains("did not have enough free space for the update: seen 1x, first 2026-12-20 22:17:00", text);
        Assert.Equal(1, text.Split("Same thing again").Length - 1);
        Assert.DoesNotContain("Nothing interesting", text);
        Assert.DoesNotContain("0x800f0805", text);
    }

    [Fact]
    public void Log_summary_stays_small()
    {
        var scanner = new UpdateLogScanner();
        scanner.Scan(new StringReader(string.Join("\n", Enumerable.Range(0, 5000).Select(i => $"2026-12-20 22:02:00, Error CSI {string.Concat(i.ToString().Select(c => (char)('a' + c - '0')))} {new string('x', 1000)}"))));
        Assert.InRange(scanner.Summarise().Length, 1, 5_000);
    }

    [Theory]
    [InlineData(@"C:\Users\Jo Smith\AppData\x", @"C:\Users\[user]\AppData\x")]
    [InlineData("mail jo@example.co.uk now", "mail [email] now")]
    [InlineData("S-1-5-21-1111111111-222222222-333333333-1001 x", "[account-id] x")]
    [InlineData("on GAMING-RIG today", "on [pc-name] today")]
    [InlineData("josmithson is not josmith", "josmithson is not [user]")]
    public void Redactor_removes_personal_details(string input, string expected) =>
        Assert.Equal(expected, new Redactor("josmith", "GAMING-RIG").Clean(input));

    [Fact]
    public void Broken_settings_do_not_stop_the_app()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "{ oops");
        Assert.False(HelperConfig.Load(path).HasKey);
        File.WriteAllText(path, """{ "apiKey": "sk-1", "helperName": "Sam", /* ok */ }""");
        Assert.True(HelperConfig.Load(path).HasKey);
        File.Delete(path);
        Assert.False(HelperConfig.Load(path).HasKey);
    }

    [Theory]
    [InlineData(401, """{"error":{"code":401,"message":"bad"}}""", AiProblem.BadKey, 1)]
    [InlineData(402, """{"error":{"code":402,"message":"credits"}}""", AiProblem.OutOfCredit, 1)]
    [InlineData(403, """{"error":{"code":403,"message":"Key limit exceeded"}}""", AiProblem.OutOfCredit, 1)]
    [InlineData(503, "<html>down</html>", AiProblem.Busy, 3)]
    [InlineData(200, """{"error":{"code":502,"message":"provider"}}""", AiProblem.Busy, 3)]
    [InlineData(200, "{}", AiProblem.Busy, 3)]
    public async Task Service_errors_are_understood_and_only_temporary_ones_retried(int status, string body, AiProblem expected, int requests)
    {
        var handler = new FakeHandler(status, body);
        var client = new OpenRouterClient(new HttpClient(handler), new HelperConfig { ApiKey = "sk-1" }, _ => TimeSpan.Zero);
        var error = await Assert.ThrowsAsync<AiException>(() => client.CompleteAsync([], [], default));
        Assert.Equal((expected, requests), (error.Problem, handler.Requests));
    }

    [Fact]
    public async Task Reply_and_cost_are_read()
    {
        var handler = new FakeHandler(200, """{"choices":[{"message":{"role":"assistant","content":"hi","extra":1}}],"usage":{"cost":0.002}}""");
        var reply = await new OpenRouterClient(new HttpClient(handler), new HelperConfig { ApiKey = "sk-1" }).CompleteAsync(new JsonArray(), [], default);
        Assert.Equal((0.002, "1"), (reply.Cost, reply.Message["extra"]!.ToString()));
    }

    private sealed class FakeHandler(int status, string body) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) });
        }
    }
}
