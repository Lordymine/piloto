// JavaScript semantics kept where they decide behavior. JSON.stringify is in Js.Stringify.cs.
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Piloto.Compat;

/// <summary>
/// JavaScript (V8) semantics that Piloto keeps where they decide behavior: replacing these operations with their .NET
/// equivalents would change results (spaces, lowercase, JSON, id equality, await resumption order).
/// </summary>
/// <remarks>
/// Use the helper from here whenever the behavior depends on the corresponding JavaScript operation; the tests check these
/// results.
/// </remarks>
internal static partial class Js
{
    // String.prototype.trim(): ECMAScript WhiteSpace and LineTerminator, including U+FEFF and excluding U+0085.
    static bool IsSpace(char c) => (int)c is 0x09 or 0x0A or 0x0B or 0x0C or 0x0D or 0x20 or 0xA0 or 0x1680
        or (>= 0x2000 and <= 0x200A) or 0x2028 or 0x2029 or 0x202F or 0x205F or 0x3000 or 0xFEFF;
    /// <summary>
    /// The <c>\s</c> class of JavaScript regular expressions, in brackets: includes U+FEFF and excludes U+0085, unlike the .NET
    /// <c>\s</c>.
    /// </summary>
    internal const string Space = @"[\t\n\v\f\r \u00A0\u1680\u2000-\u200A\u2028\u2029\u202F\u205F\u3000\uFEFF]";
    /// <summary>
    /// Rewrites a .NET pattern with JavaScript's <c>\s</c> (U+FEFF counts as a space, U+0085 does not); <c>[\s\S]</c> stays "any
    /// character". Use it in every Regex with <c>\s</c> that needs the JavaScript semantics.
    /// </summary>
    internal static string Re(string pattern)
    {
        var text = new StringBuilder();
        bool inClass = false;
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            if (c == '\\' && i + 1 < pattern.Length)
            {
                char k = pattern[i + 1];
                // \s keeps meaning "a space"; inside a class only the class members are inserted. [\s\S] stays as is.
                if (k == 's' && !(inClass && pattern.AsSpan(i).StartsWith(@"\s\S"))) text.Append(inClass ? Space[1..^1] : Space);
                else text.Append(c).Append(k);
                i++;
                continue;
            }
            if (c == '[' && !inClass) inClass = true;
            else if (c == ']' && inClass) inClass = false;
            text.Append(c);
        }
        return text.ToString();
    }
    /// <summary>
    /// <c>String.prototype.toLowerCase()</c>: full culture-independent mapping, with U+0130 →"i\u0307" and the final sigma rule
    /// (Σ at the end of a word becomes ς), using the Unicode 17 tables (<c>Unicode17</c>). .NET's <c>ToLowerInvariant</c> gets
    /// these cases wrong.
    /// </summary>
    internal static string Lower(string s)
    {
        // By code point (a surrogate pair lowers as one), with SpecialCasing: İ → i̇, and the Final_Sigma context of
        // Unicode — a cased letter before (case-ignorable marks skipped), none after.
        // Cased, Case_Ignorable and the simple lowercase mappings come from the Unicode 17 tables.
        static bool Ignorable(Rune r) => Unicode17.IsCaseIgnorable(r.Value);
        static bool Cased(Rune r) => Unicode17.IsCased(r.Value);
        var runes = new List<Rune>();
        for (int i = 0; i < s.Length; i++)
        {
            if (Rune.TryGetRuneAt(s, i, out var r)) { runes.Add(r); if (r.IsBmp) continue; i++; }
            else runes.Add(Rune.ReplacementChar); // a lone surrogate stays itself below
        }
        var lower = new StringBuilder(s.Length);
        int unit = 0;
        for (int n = 0; n < runes.Count; n++)
        {
            var r = runes[n];
            if (!Rune.TryGetRuneAt(s, unit, out _)) { lower.Append(s[unit]); unit++; continue; }
            unit += r.Utf16SequenceLength;
            if (r.Value == 0x130) { lower.Append("i\u0307"); continue; }
            if (r.Value == 0x3A3)
            {
                int b = n - 1; while (b >= 0 && Ignorable(runes[b])) b--;
                int a = n + 1; while (a < runes.Count && Ignorable(runes[a])) a++;
                bool before = b >= 0 && Cased(runes[b]);
                bool after = a < runes.Count && Cased(runes[a]);
                lower.Append(before && !after ? '\u03C2' : '\u03C3');
                continue;
            }
            lower.Append(char.ConvertFromUtf32(Unicode17.ToLower(r.Value)));
        }
        return lower.ToString();
    }
    /// <summary>
    /// <c>String.prototype.normalize</c> (NFC by default), which never throws: .NET refuses a lone surrogate, which becomes U+FFFD only for this
    /// normalization.
    /// </summary>
    internal static string Normalize(string s, NormalizationForm form = NormalizationForm.FormC)
    {
        try { return s.Normalize(form); }
        catch (ArgumentException)
        {
            var fixedText = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length
                    && char.IsLowSurrogate(s[i + 1])) { fixedText.Append(s[i]).Append(s[i + 1]); i++; }
                else fixedText.Append(char.IsSurrogate(s[i]) ? '\uFFFD' : s[i]);
            }
            return fixedText.ToString().Normalize(form);
        }
    }
    /// <summary>
    /// <c>String.prototype.trim()</c>: removes ECMAScript WhiteSpace and LineTerminator at both ends (includes U+FEFF, excludes U+0085), unlike
    /// .NET's <c>string.Trim()</c>.
    /// </summary>
    internal static string Trim(string s)
    {
        int start = 0, end = s.Length;
        while (start < end && IsSpace(s[start])) start++;
        while (end > start && IsSpace(s[end - 1])) end--;
        return s[start..end];
    }
    /// <summary><c>response.json()</c>: reads the body as UTF-8 whatever the headers' charset and drops a leading BOM.</summary>
    internal static async Task<string> Utf8(HttpContent content, CancellationToken ct)
    {
        var bytes = await content.ReadAsByteArrayAsync(ct);
        var text = new UTF8Encoding(false, false).GetString(bytes);
        return text.Length > 0 && text[0] == '﻿' ? text[1..] : text;
    }
    /// <summary>
    /// <c>Set.has(id)</c> for a JSON id: primitives by SameValueZero; an object or array from a message never repeats (it gets a
    /// unique key).
    /// </summary>
    internal static string SetKey(JsonNode? id) => id is JsonObject or JsonArray ? "o:" + Guid.NewGuid().ToString("N") : Key(id);
    /// <summary>Key of a <c>Set</c> of JSON ids: same type and same value; 0 and -0 are one number; a null node becomes "undefined".</summary>
    internal static string Key(JsonNode? id) => id is JsonValue v && v.GetValueKind() == JsonValueKind.Number
        ? "n:" + (double.Parse(v.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture) is var d && d == 0 ? 0d
            : d).ToString("R", System.Globalization.CultureInfo.InvariantCulture)
        // A string keeps its own UTF-16 units (no writer between "\ud800" and "\ud801"); booleans and null by text.
        : id is JsonValue sv && sv.GetValueKind() == JsonValueKind.String ? "s:" + sv.GetValue<string>()
        : id?.ToJsonString() ?? "undefined";
    // JSON.parse: duplicate keys keep the last value (JsonNode.Parse would throw on access). Throws JsonException on bad text.
    /// <summary>
    /// <c>a === b</c> for two JSON readings: undefined (flag false) only equals undefined, null only null, numbers as double (a single Number
    /// for 9007199254740992 and 9007199254740993), strings and booleans by value, object or array never.
    /// </summary>
    internal static bool StrictEquals(bool aDefined, JsonNode? a, bool bDefined, JsonNode? b)
    {
        if (!aDefined || !bDefined) return aDefined == bDefined;
        if (a == null || b == null) return a == null && b == null;
        if (a is not JsonValue x || b is not JsonValue y || x.GetValueKind() != y.GetValueKind()) return false;
        return x.GetValueKind() == JsonValueKind.Number
            ? double.Parse(x.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture) == double.Parse(y.ToJsonString(),
                System.Globalization.CultureInfo.InvariantCulture)
            : JsonNode.DeepEquals(x, y);
    }
    /// <summary>
    /// <c>String(value)</c> for a JSON reading: what <c>"" + value</c> gives in JavaScript (array joined by commas, "[object Object]");
    /// an object with a "toString" key throws <c>InvalidDataException</c>.
    /// </summary>
    internal static string ToText(JsonNode? node) => node switch
    {
        null => "null",
        JsonArray a => string.Join(",", a.Select(i => i is null ? "" : ToText(i))),
        // OrdinaryToPrimitive: an own "toString" (never callable in JSON) hides Object.prototype.toString.
        JsonObject o when o.ContainsKey("toString") => throw new InvalidDataException("Cannot convert object to primitive value"),
        JsonObject => "[object Object]",
        JsonValue s when s.TryGetValue<string>(out var t) => t,
        JsonValue v when v.GetValueKind() == JsonValueKind.Number =>
            NumberText(double.Parse(v.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture)),
        _ => node.ToJsonString(),
    };
    /// <summary>
    /// ECMAScript Number::toString: the fewest digits that round-trip, exponential form outside 1e-7 .. 1e21; NaN and ±Infinity
    /// spelled out.
    /// </summary>
    internal static string NumberText(double value)
    {
        if (double.IsNaN(value)) return "NaN";
        if (value == 0) return "0";
        if (double.IsInfinity(value)) return value > 0 ? "Infinity" : "-Infinity";
        if (value < 0) return "-" + NumberText(-value);
        var r = value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        int exp = 0;
        int e = r.IndexOfAny(['E', 'e']);
        if (e >= 0) { exp = int.Parse(r[(e + 1)..], System.Globalization.CultureInfo.InvariantCulture); r = r[..e]; }
        int dot = r.IndexOf('.');
        string digits = dot < 0 ? r : r[..dot] + r[(dot + 1)..];
        int n = (dot < 0 ? r.Length : dot) + exp;
        int lead = 0; while (lead < digits.Length - 1 && digits[lead] == '0') { lead++; n--; }
        digits = digits[lead..].TrimEnd('0');
        if (digits.Length == 0) return "0";
        int k = digits.Length;
        if (k <= n && n <= 21) return digits + new string('0', n - k);
        if (0 < n && n <= 21) return digits[..n] + "." + digits[n..];
        if (-6 < n && n <= 0) return "0." + new string('0', -n) + digits;
        int x = n - 1;
        string sign = x >= 0 ? "+" : "-";
        return (k == 1 ? digits : digits[0] + "." + digits[1..]) + "e" + sign + Math.Abs(x);
    }
    /// <summary>
    /// Node's <c>util.isDeepStrictEqual</c> for read JSON: same keys and values, numbers as Number compared with <c>Object.is</c>
    /// (-0 is not 0), strings and booleans by value.
    /// </summary>
    internal static bool DeepStrictEquals(JsonNode? a, JsonNode? b)
    {
        if (a == null || b == null) return a == null && b == null;
        switch (a)
        {
            case JsonObject x when b is JsonObject y:
                return x.Count == y.Count && x.All(p => y.TryGetPropertyValue(p.Key, out var v) && DeepStrictEquals(p.Value, v));
            case JsonArray x when b is JsonArray y:
                return x.Count == y.Count && x.Zip(y).All(p => DeepStrictEquals(p.First, p.Second));
            case JsonValue x when b is JsonValue y && x.GetValueKind() == y.GetValueKind():
                if (x.GetValueKind() != JsonValueKind.Number) return JsonNode.DeepEquals(x, y);
                double m = double.Parse(x.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture),
                    n = double.Parse(y.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);
                return m.Equals(n) && double.IsNegative(m) == double.IsNegative(n);
            default: return false;
        }
    }
    /// <summary>
    /// <c>JSON.parse(value)</c> for a JSON reading: absent is a SyntaxError (<c>JsonException</c>); any other value becomes text first
    /// (<c>ToText</c>).
    /// </summary>
    internal static JsonNode? ParseValue(bool present, JsonNode? value)
    {
        if (!present) throw new JsonException("\"undefined\" is not valid JSON");
        try { return Parse(ToText(value)); }
        catch (InvalidDataException e) { throw new JsonException(e.Message, e); }
    }
    /// <summary>
    /// Maximum accepted JSON depth (the same as V8 in practice): deeper text fails with <c>JsonException</c>
    /// instead of overflowing the stack.
    /// </summary>
    internal const int MaxDepth = 512;
    /// <summary>
    /// <c>JSON.parse</c>: a repeated key keeps the last value (at the first one's position) and a lone surrogate is preserved; .NET's
    /// <c>JsonNode.Parse</c> would throw on access. Throws <c>JsonException</c> on invalid or too deep text.
    /// </summary>
    internal static JsonNode? Parse(string text)
    {
        // Deeper text fails cleanly here instead of exhausting the stack while the tree is built.
        JsonDocument doc;
        // Text the runtime cannot transcode (a lone surrogate already in the string) is invalid data too.
        try { doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = MaxDepth }); }
        catch (ArgumentException e) { throw new JsonException(e.Message, e); }
        using var owned = doc;
        // A property name the runtime cannot materialize (a lone surrogate) is invalid data, never another exception.
        try { return Build(doc.RootElement); }
        catch (InvalidOperationException e) { throw new JsonException(e.Message, e); }
    }
    static JsonNode? Build(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => BuildObject(e),
        JsonValueKind.Array => new JsonArray(e.EnumerateArray().Select(Build).ToArray()),
        JsonValueKind.Null => null,
        JsonValueKind.String => JsonValue.Create(StringOf(e)),
        _ => JsonValue.Create(e.Clone()),
    };
    // JSON.parse keeps a lone surrogate ("\ud800"); System.Text.Json refuses to materialize it.
    static string StringOf(JsonElement e)
    {
        try { return e.GetString()!; }
        catch (InvalidOperationException) { return Unescape(e.GetRawText()); }
    }
    static string Unescape(string raw)
    {
        var text = new StringBuilder();
        for (int i = 1; i < raw.Length - 1; i++)
        {
            char c = raw[i];
            if (c != '\\') { text.Append(c); continue; }
            char k = raw[++i];
            text.Append(k switch
            {
                'b' => '\b', 'f' => '\f', 'n' => '\n', 'r' => '\r', 't' => '\t',
                'u' => (char)Convert.ToInt32(raw.Substring(i + 1, 4), 16),
                _ => k,
            });
            if (k == 'u') i += 4;
        }
        return text.ToString();
    }
    static JsonObject BuildObject(JsonElement e)
    {
        var o = new JsonObject();
        // A repeated key keeps the position of its first occurrence and the last value, like JSON.parse.
        foreach (var p in e.EnumerateObject()) o[p.Name] = Build(p.Value);
        return o;
    }
    /// <summary>
    /// JavaScript's <c>await</c>: always resumes in a later microtask (<c>Task.Yield</c>), even when the task already completed or failed;
    /// on the UI thread this comes back through the message queue.
    /// </summary>
    internal static async Task Await(Task task)
    {
        try { await task; }
        catch { await Task.Yield(); throw; }
        await Task.Yield();
    }
    /// <summary>
    /// Version of <c>Await</c> with a result: on success or on exception, it also resumes only in a later microtask, like a rejected
    /// promise in JavaScript.
    /// </summary>
    internal static async Task<T> Await<T>(Task<T> task)
    {
        T value;
        // A rejected promise also resumes in a later microtask.
        try { value = await task; }
        catch { await Task.Yield(); throw; }
        await Task.Yield();
        return value;
    }
}
