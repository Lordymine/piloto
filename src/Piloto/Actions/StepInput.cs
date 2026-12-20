// The fields of one step as a model sent them, and the Step built from them.
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Desktop;
namespace Piloto.Actions;

/// <summary>
/// The catalog view that a validation reads once for the whole batch (the <c>open</c> steps that name an installed app).
/// </summary>
/// <param name="Live">The installed-app check is the real catalog (not a test's predicate).</param>
/// <param name="View">The catalog snapshot read for this batch, when real.</param>
/// <param name="Trusted">The view is the executor's own snapshot or a freshly read one.</param>
/// <param name="Installed">A test's predicate for installed apps, when not real.</param>
internal sealed record OpenCatalog(bool Live, WindowsApps.Snapshot? View, bool Trusted, Func<string, bool>? Installed);

/// <summary>
/// A step being validated: the raw JSON fields (read with JavaScript's number rules) and the fields of the
/// <see cref="Step"/> being built. The handlers read and fill in what their action keeps.
/// </summary>
internal sealed class StepInput
{
    readonly JsonObject node;

    /// <summary>Reads the fields every action shares (text, x, y, w, h).</summary>
    internal StepInput(string action, JsonObject node, OpenCatalog catalog)
    {
        (Action, this.node, Catalog) = (action, node, catalog);
        Text = node["text"] is JsonValue tv && tv.TryGetValue<string>(out var t) ? t : null;
        (X, Y, W, H) = (Number("x"), Number("y"), Number("w"), Number("h"));
    }

    /// <summary>The already validated action name.</summary>
    internal string Action { get; }
    /// <summary>The batch's catalog view, for the <c>open</c> step.</summary>
    internal OpenCatalog Catalog { get; }
    /// <summary>The text field; an action may replace it (open: the resolved name) or drop it (drag, volume).</summary>
    internal string? Text { get; set; }
    /// <summary>The position and size fields as they came (kept for every action).</summary>
    internal double? X { get; }
    /// <inheritdoc cref="X"/>
    internal double? Y { get; }
    /// <inheritdoc cref="X"/>
    internal double? W { get; }
    /// <inheritdoc cref="X"/>
    internal double? H { get; }
    /// <summary>Scroll amount (scroll only).</summary>
    internal int? Dy { get; set; }
    /// <summary>Recording duration in seconds (record only).</summary>
    internal int? Seconds { get; set; }
    /// <summary>End of the drag (drag only).</summary>
    internal double? X2 { get; set; }
    /// <inheritdoc cref="X2"/>
    internal double? Y2 { get; set; }
    /// <summary>Drag path (drag only).</summary>
    internal double[][]? Path { get; set; }
    /// <summary>Target of the window or volume.</summary>
    internal string? Target { get; set; }
    /// <summary>Index of the numbered control in the hints (any action that acts on the screen).</summary>
    internal int? Element { get; set; }
    /// <summary>Volume level, change and mute (volume only).</summary>
    internal int? Level { get; set; }
    /// <inheritdoc cref="Level"/>
    internal int? Change { get; set; }
    /// <inheritdoc cref="Level"/>
    internal bool? Mute { get; set; }
    /// <summary>The catalog entries an open step was accepted with (bound to the built step).</summary>
    internal WindowsApp[]? Accepted { get; set; }

    /// <summary>The raw JSON field.</summary>
    internal JsonNode? this[string key] => node[key];

    /// <summary>The field is present (even if invalid).</summary>
    internal bool Present(string key) => node[key] != null;

    /// <summary>A JSON number (any double, including non-finite), or null.</summary>
    internal double? Number(string key) => Number(node[key]);

    /// <summary>A JSON number node as a double, or null.</summary>
    internal static double? Number(JsonNode? value) =>
        value is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<double>(out var n) ? n : null;

    /// <summary>A JSON number that is a finite integer within the int range, or null.</summary>
    internal int? Integer(string key) =>
        Number(key) is double n && double.IsFinite(n) && Math.Truncate(n) == n && Math.Abs(n) <= int.MaxValue ? (int)n : null;

    /// <summary>A trimmed string field, or null when it is not a string.</summary>
    internal string? TrimmedString(string key) =>
        node[key] is JsonValue value && value.TryGetValue<string>(out var text) ? Piloto.Compat.Js.Trim(text) : null;

    /// <summary>
    /// "Invalid element" unless the element index is a whole number from 1 to 80; reads it into <see cref="Element"/>.
    /// </summary>
    internal void CheckElement()
    {
        if (!Present("element")) return;
        Element = Integer("element");
        if (Element is not (>= 1 and <= 80)) throw new InvalidDataException("Invalid element");
    }

    /// <summary>"Invalid position" unless x and y are in 0–1000 (when required, or when one of them came).</summary>
    internal void CheckPosition(bool required)
    {
        if (required || Present("x") || Present("y"))
            if (X is not (>= 0 and <= 1000) || Y is not (>= 0 and <= 1000)) throw new InvalidDataException("Invalid position");
    }

    /// <summary>"Invalid region" unless w and h are positive, finite and inside the screen (box, line, copy_region).</summary>
    internal void CheckRegion()
    {
        if (W is not > 0 || H is not > 0 || !double.IsFinite(W.Value) || !double.IsFinite(H.Value) || X + W > 1000 || Y + H > 1000)
            throw new InvalidDataException("Invalid region");
    }

    /// <summary>The validated step.</summary>
    internal Step Build() => new(Action, Text, X, Y, W, H, Dy, Seconds, X2, Y2, Path, Target, Level, Change, Mute, Element);
}
