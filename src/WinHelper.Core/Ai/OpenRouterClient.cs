using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WinHelper.Core.Ai;

public enum AiProblem { Offline, BadKey, OutOfCredit, Busy, Other }

public sealed class AiException(AiProblem problem, string message, Exception? inner = null) : Exception(message, inner)
{
    public AiProblem Problem { get; } = problem;
}

public sealed record AiReply(JsonObject Message, double Cost);

public interface IAiClient
{
    Task<AiReply> CompleteAsync(JsonArray messages, JsonArray tools, CancellationToken ct);
}

/// <summary>Minimal client for OpenRouter's chat completions endpoint.</summary>
public sealed class OpenRouterClient(HttpClient http, HelperConfig config, Func<int, TimeSpan>? retryDelay = null) : IAiClient
{
    private const int Attempts = 3;
    private readonly Func<int, TimeSpan> _retryDelay = retryDelay ?? (attempt => TimeSpan.FromSeconds(2 * attempt));

    public async Task<AiReply> CompleteAsync(JsonArray messages, JsonArray tools, CancellationToken ct)
    {
        if (!config.HasKey) throw new AiException(AiProblem.BadKey, "No API key is set up.");

        var body = new JsonObject
        {
            ["model"] = config.Model,
            ["messages"] = messages.DeepClone(),
            ["tools"] = tools.DeepClone(),
            ["max_tokens"] = 4000,
            // Only use providers that don't keep the data for training.
            ["provider"] = new JsonObject { ["data_collection"] = "deny" },
        }.ToJsonString();

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await SendAsync(body, ct);
            }
            catch (AiException e) when (e.Problem is AiProblem.Busy or AiProblem.Offline && attempt < Attempts)
            {
                await Task.Delay(_retryDelay(attempt), ct);
            }
        }
    }

    private async Task<AiReply> SendAsync(string body, CancellationToken ct)
    {
        HttpStatusCode status;
        string text;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, config.BaseUrl.TrimEnd('/') + "/chat/completions")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey.Trim());
            using var response = await http.SendAsync(request, ct);
            status = response.StatusCode;
            text = await response.Content.ReadAsStringAsync(ct);
        }
        catch (HttpRequestException e)
        {
            throw new AiException(AiProblem.Offline, "Couldn't reach the AI service.", e);
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new AiException(AiProblem.Offline, "The AI service took too long to answer.", e);
        }

        JsonNode? json;
        try { json = JsonNode.Parse(text); }
        catch (JsonException) { json = null; }

        // OpenRouter can also report a provider's failure inside a 200 response.
        var choice = (json?["choices"] as JsonArray)?.FirstOrDefault();
        var error = json?["error"] ?? choice?["error"];
        if ((int)status >= 400 || error is not null) throw ToException((int)status, error);

        if (choice?["message"] is not JsonObject message)
            throw new AiException(AiProblem.Busy, "The AI service sent an empty answer.");

        // Kept whole, because some models need their own extra fields sent back on the next turn.
        return new AiReply((JsonObject)message.DeepClone(), ReadCost(json!));
    }

    private static double ReadCost(JsonNode json) =>
        json["usage"]?["cost"] is JsonValue v && v.TryGetValue<double>(out var cost) ? cost : 0;

    private static AiException ToException(int status, JsonNode? error)
    {
        if (status < 400) status = error?["code"] is JsonValue v && v.TryGetValue<int>(out var code) ? code : 502;
        var detail = error?["message"]?.ToString() ?? "";
        var problem = status switch
        {
            401 => AiProblem.BadKey,
            402 => AiProblem.OutOfCredit,
            // 403 is used both for a key that reached its spending cap and for refused content.
            403 when detail.Contains("limit", StringComparison.OrdinalIgnoreCase) => AiProblem.OutOfCredit,
            408 or 429 or >= 500 => AiProblem.Busy,
            _ => AiProblem.Other,
        };
        return new AiException(problem, $"AI service error {status}: {detail}");
    }
}
