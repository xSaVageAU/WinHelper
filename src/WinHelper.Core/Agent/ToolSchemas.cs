using System.Text.Json.Nodes;

namespace WinHelper.Core.Agent;

/// <summary>The complete list of things the AI can do. There is deliberately no way to run a command.</summary>
internal static class ToolSchemas
{
    public const string AskUser = "ask_user";
    public const string ShowAnswer = "show_answer";
    public const string NoFix = "none";

    public static JsonArray Build(IEnumerable<ICheck> checks, IEnumerable<IFix> fixes)
    {
        var tools = new JsonArray();
        foreach (var check in checks) tools.Add(Tool(check.Id, check.AiDescription, new JsonObject()));

        tools.Add(Tool(AskUser, "Ask the person one short, plain question. They can pick an option or type their own answer.", new JsonObject
        {
            ["question"] = Field("string", "One short question without technical words."),
            ["options"] = List("Two to five short answers to pick from."),
        }, "question", "options"));

        var fixIds = new JsonArray(NoFix);
        foreach (var fix in fixes) fixIds.Add(fix.Id);
        tools.Add(Tool(ShowAnswer, "Show the person what is wrong and what to do next. Ends your turn.", new JsonObject
        {
            ["headline"] = Field("string", "What's wrong, in one plain sentence of at most 12 words."),
            ["explanation"] = Field("string", "Two to four short sentences: what's happening, and why it causes what they see."),
            ["confidence"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("sure", "likely", "unsure") },
            ["steps"] = List("Steps for them to follow, in order. Leave empty when suggesting a fix or when nothing needs doing."),
            ["fix_id"] = new JsonObject { ["type"] = "string", ["enum"] = fixIds, ["description"] = "The fix to offer, or none." },
            ["needs_helper"] = Field("boolean", "True when their helper should look at it next."),
        }, "headline", "explanation", "confidence", "steps", "fix_id", "needs_helper"));
        return tools;
    }

    private static JsonObject Tool(string name, string description, JsonObject properties, params string[] required)
    {
        var requiredNames = new JsonArray();
        foreach (var r in required) requiredNames.Add(r);
        return new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = name,
                ["description"] = description,
                ["parameters"] = new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = requiredNames },
            },
        };
    }

    private static JsonObject Field(string type, string description) => new() { ["type"] = type, ["description"] = description };

    private static JsonObject List(string description) =>
        new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = description };
}
