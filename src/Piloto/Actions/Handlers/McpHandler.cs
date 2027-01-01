// mcp: the tools and resources of the MCP servers the user configured in mcp.json.
using System.Text.Json.Nodes;
using Piloto.Infrastructure;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>mcp</c>: from a JSON object in text, lists the configured MCP servers ({list:true}), the tools, resources or
/// prompts of one server ({server:"name"}, plus resources:true or prompts:true), reads one resource
/// ({server,resource:"uri"}), fills one prompt ({server,prompt:"name",arguments:{}}) or calls one tool
/// ({server,tool,arguments}). Reviewed, since a server can do anything (the list only reads mcp.json). The screen does
/// not change, so it is untargeted.
/// </summary>
internal sealed class McpHandler : StepHandler
{
    /// <summary>The most characters of a result returned to the model.</summary>
    internal const int MaxChars = 20000;
    /// <summary>How long a call has, in seconds (a server may take a while to start).</summary>
    internal const int TimeoutSeconds = 60;

    /// <summary>What one mcp step asks for.</summary>
    internal sealed record Request(bool List, string Server, string? Tool, JsonObject Arguments, bool Resources,
        string? Resource, bool Prompts = false, string? Prompt = null, bool Authorize = false);

    /// <inheritdoc/>
    internal override string Action => "mcp";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <summary>The list only reads mcp.json; anything that starts a server or uses it is reviewed.</summary>
    internal override bool NeedsReview(Step step)
    {
        try { return !Parse(step.text).List; }
        catch (InvalidDataException) { return true; }
    }
    /// <summary>Nothing is sent to the screen: an unchanged screen is not a failed input.</summary>
    internal override bool Untargeted(Step step) => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;

    /// <inheritdoc/>
    protected override void ValidateBefore(StepInput input) => Parse(input.Text);

    /// <summary>The step: list every server, list a server's tools or resources, read a resource or call a tool.
    /// Throws when unusable.</summary>
    internal static Request Parse(string? text)
    {
        JsonObject? json = null;
        try { json = JsonNode.Parse(text ?? "") as JsonObject; } catch (System.Text.Json.JsonException) { }
        if (json == null)
            throw new InvalidDataException("mcp needs a JSON object in text (list, server, tool, resources, resource, arguments)");
        var list = json["list"] is JsonValue lv && lv.TryGetValue<bool>(out var all) && all;
        if (list) return new Request(true, "", null, new JsonObject(), false, null);
        var server = json["server"] is JsonValue sv && sv.TryGetValue<string>(out var s) ? s : null;
        if (string.IsNullOrWhiteSpace(server))
            throw new InvalidDataException("mcp needs the name of a server (or list: true)");
        var tool = json["tool"] is JsonValue tv && tv.TryGetValue<string>(out var t) ? t : null;
        var arguments = json["arguments"] as JsonObject ?? new JsonObject();
        var resources = json["resources"] is JsonValue rv && rv.TryGetValue<bool>(out var rs) && rs;
        var resource = json["resource"] is JsonValue rsv && rsv.TryGetValue<string>(out var ru) ? ru : null;
        var prompts = json["prompts"] is JsonValue pv && pv.TryGetValue<bool>(out var ps) && ps;
        var prompt = json["prompt"] is JsonValue pmv && pmv.TryGetValue<string>(out var pm) ? pm : null;
        var authorize = json["authorize"] is JsonValue av && av.TryGetValue<bool>(out var au) && au;
        return new Request(false, server!, string.IsNullOrWhiteSpace(tool) ? null : tool, arguments, resources,
            string.IsNullOrWhiteSpace(resource) ? null : resource, prompts, string.IsNullOrWhiteSpace(prompt) ? null : prompt, authorize);
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var request = Parse(step.text);
        if (context.Subagent) Subagent.CheckMcp(request.List, request.Tool, request.Authorize);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(context.Token);
        // A login in the browser can take minutes; the other MCP calls are quick.
        limit.CancelAfter(request.Authorize ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(TimeoutSeconds));
        var servers = new McpServers(McpServers.File);
        if (request.Authorize)
        {
            var config = servers.Server(request.Server);
            if (config.Url == null) throw new InvalidDataException("The MCP server has no address to authorize.");
            await new McpAuth(servers.AuthFile).AuthorizeInteractive(request.Server, config.Url, null,
                text => context.Desktop.Status(text), limit.Token);
            context.Append("Authorized " + request.Server + ".");
            return true;
        }
        try
        {
        var text = request.List ? servers.Names()
            : request.Resource is { } resource ? await servers.ReadResource(request.Server, resource, limit.Token)
            : request.Resources ? await servers.Resources(request.Server, limit.Token)
            : request.Prompt is { } prompt ? await servers.GetPrompt(request.Server, prompt, request.Arguments, limit.Token)
            : request.Prompts ? await servers.Prompts(request.Server, limit.Token)
            : request.Tool is { } tool ? await Call(servers, request.Server, tool, request.Arguments, limit.Token)
            : await servers.Tools(request.Server, limit.Token);
        context.Append(text.Length == 0 ? "(nothing returned)" : text.Length > MaxChars ? text[..MaxChars] + "…" : text);
        }
        catch (McpUnauthorizedException e)
        {
            throw new InvalidDataException(e.Message + " Authorize it with {\"server\":\"" + request.Server
                + "\",\"authorize\":true}.", e);
        }
        return true;
    }

    static async Task<string> Call(McpServers servers, string server, string tool, JsonObject arguments, CancellationToken ct)
    {
        var result = await servers.Call(server, tool, arguments, ct);
        return result.IsError ? "MCP error: " + result.Text : result.Text;
    }
}