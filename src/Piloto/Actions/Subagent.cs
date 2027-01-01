// The read-only rules of a delegated sub-agent: the actions it may run and the tool it sees.
using System.Text.Json.Nodes;
namespace Piloto.Actions;

/// <summary>
/// The sub-agent a `delegate` step starts: it can search and read (the web, files, folders and a hidden browser)
/// but never change the computer, so it runs without the guard; local files and MCP servers still ask for a review. Its tool is the desktop tool with only
/// the allowed actions, and its prompt says what it is.
/// </summary>
internal static class Subagent
{
    /// <summary>The actions a sub-agent may run: everything that only reads.</summary>
    internal static readonly string[] Allowed =
        ["fetch", "read_file", "find_files", "search_text", "web_search", "render", "browser", "mcp"];

    /// <summary>
    /// The actions of a sub-agent running beside others: only stateless reads (no shared browser page, no MCP process,
    /// no screen input), so two concurrent turns never fight over one resource.
    /// </summary>
    internal static readonly string[] ParallelAllowed =
        ["fetch", "read_file", "find_files", "search_text", "web_search"];

    /// <summary>The roles a delegate step may ask for.</summary>
    internal static readonly string[] Roles = ["research", "review"];

    /// <summary>What a sub-agent is told about itself (appended to the preferences of its prompt), by role.</summary>
    internal static string Instructions(string role, bool canAct = false) => canAct
        ? "You are a sub-agent of Piloto that can act on the computer with the same guard as the main agent: every step " +
          "you propose is checked (and confirmed by the person when confirmations are on). Work on the task alone and " +
          "answer with one short text: what you did and what you found."
        : role == "review"
        ? "You are a read-only review sub-agent of Piloto. You can read files, folders, web pages and MCP resources, but you " +
          "cannot change anything on the computer. Check the work described in the task against the files and say concrete " +
          "problems (where and why) or that it looks correct. Be skeptical and brief: the main agent reads one text."
        : "You are a read-only research sub-agent of Piloto. You can search the web and read pages, files, folders and a " +
          "hidden browser, but you cannot change anything on the computer. Work on the task alone and answer with one " +
          "short, complete text: the result the main agent will read. Do not ask for confirmation.";

    /// <summary>A delegated task: its text, its role and whether it runs beside other sub-agents.</summary>
    internal sealed record Delegation(string Task, string Role = "research", bool Parallel = false, string? Name = null,
        bool CanAct = false);

    /// <summary>
    /// The delegation of a delegate step: plain text is a research task; a JSON object may hold the task and a role
    /// (<see cref="Roles"/>). Anything else is an invalid step.
    /// </summary>
    internal static Delegation Parse(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith('{'))
        {
            JsonObject? json = null;
            try { json = JsonNode.Parse(trimmed) as JsonObject; } catch (System.Text.Json.JsonException) { }
            if (json != null && (string?)json["task"] is { Length: > 0 } task)
            {
                var role = (string?)json["role"] ?? "research";
                if (!Roles.Contains(role)) throw new InvalidDataException("Unknown sub-agent role: " + role);
                var name = (string?)json["name"] is { } given && given.Trim() is { Length: > 0 } named ? named : null;
                var act = json["act"] is JsonValue av && av.TryGetValue<bool>(out var can) && can;
                if (act && role == "review") throw new InvalidDataException("A review sub-agent does not act.");
                return new Delegation(task, role, Name: name, CanAct: act);
            }
        }
        return new Delegation(text);
    }

    /// <summary>The desktop tool with only the allowed actions (the base tool stays intact).</summary>
    internal static JsonObject Tool(JsonObject tool, bool parallel = false, bool canAct = false)
    {
        var allowed = canAct ? Allowed.Concat(["open", "move", "click", "double_click", "right_click", "scroll", "press", "type", "paste",
            "label", "box", "line", "copy_region", "record", "wait", "drag", "window", "volume", "set_value", "toggle", "read_control", "write_file", "remember",
            "forget", "clipboard", "focus_window", "open_url", "edit_file", "open_path", "download"]).ToArray()
            : parallel ? ParallelAllowed : Allowed;
        var copy = tool.DeepClone().AsObject();
        var actions = copy["parameters"]!["properties"]!["steps"]!["items"]!["properties"]!["action"]!["enum"]!.AsArray();
        for (int i = actions.Count - 1; i >= 0; i--)
            if (actions[i] is not JsonValue v || !v.TryGetValue<string>(out var name) || !allowed.Contains(name)) actions.RemoveAt(i);
        copy["description"] = "Read-only research tool (no action changes the computer). " + (string?)tool["description"];
        return copy;
    }

    /// <summary>
    /// Refuses an MCP call that would use a server's tool: a sub-agent reads MCP (lists servers, tools, resources and
    /// prompts, reads a resource, fills a prompt) but never runs one, since a tool can change anything.
    /// </summary>
    internal static void CheckMcp(bool list, string? tool, bool authorize = false)
    {
        if (authorize) throw new InvalidDataException("The sub-agent cannot authorize MCP servers.");
        if (!list && tool != null) throw new InvalidDataException("The sub-agent can only read MCP: no tool calls.");
    }

    /// <summary>Refuses a batch with any action a sub-agent may not run (nothing runs then).</summary>
    internal static void Check(IEnumerable<Step> steps, bool parallel = false, bool canAct = false)
    {
        if (canAct && parallel) throw new InvalidDataException("A sub-agent that acts cannot run in parallel.");
        var allowed = canAct ? ActionDispatcher.Actions.Where(a => a != "delegate").ToArray()
            : parallel ? ParallelAllowed : Allowed;
        foreach (var step in steps)
            if (!allowed.Contains(step.action))
                throw new InvalidDataException("The sub-agent can only read: " + step.action);
    }
}