using System.Text.Json;

namespace WinHelper.Core;

/// <summary>Settings prepared by the person giving the app away (winhelper.json, next to the exe).</summary>
public sealed record HelperConfig
{
    public const string FileName = "winhelper.json";

    public string ApiKey { get; init; } = "";
    public string Model { get; init; } = "anthropic/claude-haiku-5.5";
    public string BaseUrl { get; init; } = "https://openrouter.ai/api/v1";

    /// <summary>Who the report goes to, e.g. "Sam".</summary>
    public string HelperName { get; init; } = "";

    /// <summary>Anything worth knowing about this PC: parts, quirks, past problems.</summary>
    public string PcNotes { get; init; } = "";

    public bool HasKey => !string.IsNullOrWhiteSpace(ApiKey) && !ApiKey.Contains("PASTE", StringComparison.OrdinalIgnoreCase);

    public string HelperOr(string fallback) => string.IsNullOrWhiteSpace(HelperName) ? fallback : HelperName.Trim();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>A missing or broken file gives default settings: the app still opens and can still make a report.</summary>
    public static HelperConfig Load(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<HelperConfig>(File.ReadAllText(path), Options) ?? new()
                : new();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }
}
