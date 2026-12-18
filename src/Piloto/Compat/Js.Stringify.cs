// JavaScript semantics kept where they decide behavior: JSON.stringify (key order, escaping, numbers, depth) and the
// conversion of plain values to JsonNode.
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Piloto.Compat;

internal static partial class Js
{
    /// <summary>
    /// Serializer options for <c>JSON.stringify</c>: non-ASCII and '+' stay literal, and the maximum depth is <c>MaxDepth</c> (not
    /// the .NET default of 64).
    /// </summary>
    internal static readonly JsonSerializerOptions Json =
        new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = MaxDepth };
    /// <summary>The same rules as <c>Json</c> for a <c>Utf8JsonWriter</c> (relaxed escaping, depth <c>MaxDepth</c>).</summary>
    internal static readonly JsonWriterOptions Writer =
        new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = MaxDepth };
    /// <summary>
    /// <c>JSON.stringify</c> of a node: strings escaped as in ECMAScript (a lone surrogate becomes \udXXX, never U+FFFD), so that RPC ids
    /// and texts keep their UTF-16 units on the wire; numbers as Number::toString, booleans and null by their JSON text.
    /// </summary>
    internal static string Stringify(JsonNode? node)
    {
        var text = new StringBuilder();
        Write(text, node);
        return text.ToString();
    }
    static void Write(StringBuilder text, JsonNode? node)
    {
        switch (node)
        {
            case null: text.Append("null"); break;
            case JsonObject o:
                WriteObject(text, o.Select(pair => (pair.Key, (object?)pair.Value)).ToList(), 0);
                break;
            case JsonArray a:
                text.Append('[');
                for (int i = 0; i < a.Count; i++) { if (i > 0) text.Append(','); Write(text, a[i]); }
                text.Append(']');
                break;
            case JsonValue v when v.GetValueKind() == JsonValueKind.String && v.TryGetValue<string>(out var str): Quote(text, str); break;
            // A typed double in memory (NaN or ±Infinity included) is read as is; raw JSON number text is parsed.
            case JsonValue v when v.TryGetValue<double>(out var d): Number(text, d); break;
            case JsonValue v when v.TryGetValue<float>(out var f): Number(text, f); break;
            case JsonValue v when v.GetValueKind() == JsonValueKind.Number:
                Number(text, double.Parse(v.ToJsonString(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture));
                break;
            default: text.Append(node.ToJsonString(Json)); break;
        }
    }
    static void Quote(StringBuilder text, string value)
    {
        text.Append('"');
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '"': text.Append("\\\""); break;
                case '\\': text.Append("\\\\"); break;
                case '\b': text.Append("\\b"); break;
                case '\f': text.Append("\\f"); break;
                case '\n': text.Append("\\n"); break;
                case '\r': text.Append("\\r"); break;
                case '\t': text.Append("\\t"); break;
                default:
                    bool lone = char.IsHighSurrogate(c) ? !(i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                        : char.IsLowSurrogate(c) && !(i > 0 && char.IsHighSurrogate(value[i - 1]));
                    if (c < 0x20 || lone) text.Append("\\u")
                        .Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                    else text.Append(c);
                    break;
            }
        }
        text.Append('"');
    }
    /// <summary>
    /// <c>JSON.stringify</c> of any payload (including anonymous RPC envelopes) through the same writer: strings keep their UTF-16 units
    /// and the keys come out in JavaScript order (indexes in order, then insertion).
    /// </summary>
    internal static string Stringify(object? value)
    {
        var text = new StringBuilder();
        WriteValue(text, value, 0);
        return text.ToString();
    }
    static void WriteValue(StringBuilder text, object? value, int depth)
    {
        if (depth > MaxDepth) throw new JsonException("The JSON value is too deep.");
        switch (value)
        {
            case null: text.Append("null"); return;
            case JsonNode node: Write(text, node); return;
            case string str: Quote(text, str); return;
            case bool b: text.Append(b ? "true" : "false"); return;
            case char c: Quote(text, c.ToString()); return;
            case byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal:
                Number(text, Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture)); return;
            case Enum e: Quote(text, e.ToString()); return;
            case System.Collections.IDictionary map:
            {
                var pairs = new List<(string, object?)>();
                foreach (System.Collections.DictionaryEntry entry in map) pairs.Add(
                    (Convert.ToString(entry.Key, System.Globalization.CultureInfo.InvariantCulture) ?? "", entry.Value));
                WriteObject(text, pairs, depth);
                return;
            }
            case System.Collections.IEnumerable items:
            {
                text.Append('[');
                bool first = true;
                foreach (var item in items) { if (!first) text.Append(','); first = false; WriteValue(text, item, depth + 1); }
                text.Append(']');
                return;
            }
        }
        var properties = value.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0)
            .Select(p => ((p.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonPropertyNameAttribute), false)
                .FirstOrDefault() as System.Text.Json.Serialization.JsonPropertyNameAttribute)?.Name ?? p.Name, p.GetValue(value)))
            .ToList();
        WriteObject(text, properties, depth);
    }
    // Object keys in the order JSON.stringify enumerates them: array-index keys ascending, then insertion order.
    static void WriteObject(StringBuilder text, List<(string key, object? value)> pairs, int depth)
    {
        static bool Index(string key) => key.Length > 0 && (key == "0" || key[0] != '0') && key.All(char.IsAsciiDigit)
            && ulong.TryParse(key, out var n) && n < 4294967295UL;
        var ordered = pairs.Where(p => Index(p.key)).OrderBy(p => ulong.Parse(p.key, System.Globalization.CultureInfo.InvariantCulture))
            .Concat(pairs.Where(p => !Index(p.key)));
        text.Append('{');
        bool first = true;
        foreach (var (key, item) in ordered)
        {
            if (!first) text.Append(',');
            first = false;
            Quote(text, key);
            text.Append(':');
            WriteValue(text, item, depth + 1);
        }
        text.Append('}');
    }
    /// <summary>
    /// A payload as JSON nodes built in memory (no UTF-8 writer in between), so that a lone surrogate in a string survives. Throws
    /// <c>JsonException</c> beyond <c>MaxDepth</c>.
    /// </summary>
    internal static JsonNode? ToNode(object? value, int depth = 0)
    {
        if (depth > MaxDepth) throw new JsonException("The JSON value is too deep.");
        switch (value)
        {
            case null: return null;
            case JsonNode node: return node.DeepClone();
            case string str: return JsonValue.Create(str);
            case bool b: return JsonValue.Create(b);
            case char c: return JsonValue.Create(c.ToString());
            case byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal:
                return JsonValue.Create(Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture));
            case Enum e: return JsonValue.Create(e.ToString());
            case System.Collections.IDictionary map:
            {
                var o = new JsonObject();
                foreach (System.Collections.DictionaryEntry entry in map) o[Convert.ToString(entry.Key,
                    System.Globalization.CultureInfo.InvariantCulture) ?? ""] = ToNode(entry.Value, depth + 1);
                return o;
            }
            case System.Collections.IEnumerable items:
            {
                var a = new JsonArray();
                foreach (var item in items) a.Add(ToNode(item, depth + 1));
                return a;
            }
        }
        var result = new JsonObject();
        foreach (var p in value.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0))
            result[(p.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonPropertyNameAttribute), false)
                .FirstOrDefault() as System.Text.Json.Serialization.JsonPropertyNameAttribute)?.Name ?? p.Name] =
                ToNode(p.GetValue(value), depth + 1);
        return result;
    }
    // A Number as JSON.stringify writes it: ECMAScript Number::toString, -0 as 0, NaN and ±Infinity as null.
    static void Number(StringBuilder text, double value)
    {
        if (!double.IsFinite(value)) { text.Append("null"); return; }
        text.Append(value == 0 ? "0" : NumberText(value));
    }
}
