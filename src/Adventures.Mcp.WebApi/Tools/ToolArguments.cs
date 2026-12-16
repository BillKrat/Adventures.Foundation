using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace Adventures.Mcp.WebApi;

/// <summary>What a tool answers: the text the model sees, and whether it is an error (a refusal or an outage), so the model sees the reason. The gateway's one result record; the MCP edge maps it to the protocol's result.</summary>
public sealed record McpToolOutcome(string Text, bool IsError);

internal static class ToolArguments
{
    /// <summary>The arguments of one call as a JSON object, whatever form the caller gave them (JSON elements from the protocol, or plain values).</summary>
    public static JsonObject ToJson(AIFunctionArguments arguments)
    {
        var result = new JsonObject();
        foreach (var pair in arguments)
        {
            result[pair.Key] = pair.Value switch
            {
                null => null,
                JsonElement element => JsonNode.Parse(element.GetRawText()),
                JsonNode node => node.DeepClone(),
                _ => JsonSerializer.SerializeToNode(pair.Value),
            };
        }

        return result;
    }
}
