// Reading of an OpenAI-compatible chat completions response.
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Piloto.Compat;
namespace Piloto.Models;

/// <summary>
/// Reading of the OpenAI-compatible chat completions response: a single JSON or an SSE stream,
/// with strict validation of choices and tool calls. Used by the chat clients (ChatClient and gateways).
/// </summary>
internal static class ChatStream
{
    const int MaxBytes = 1024 * 1024;
    static InvalidDataException Invalid() => new("The model sent an invalid response.");
    static InvalidDataException Unsupported() => new("Unsupported tool request.");
    static InvalidDataException Failed() => new("The model stream failed.");
    // JSON parse errors can include private text from the model.
    static JsonNode? Parse(string text)
    {
        try { return Js.Parse(text); }
        catch (JsonException) { throw Invalid(); }
    }
    static bool IsObject(JsonNode? value) => value is JsonObject;
    static bool IsString(JsonNode? value) => value is JsonValue v && v.GetValueKind() == JsonValueKind.String;
    static string Str(JsonNode? value) => value!.GetValue<string>();
    // value != null in JavaScript: present and not JSON null.
    static bool Set(JsonObject o, string key) => o.TryGetPropertyValue(key, out var v) && v != null;
    // value !== undefined && value !== 0
    static bool NonZeroIndex(JsonObject o) => o.TryGetPropertyValue("index", out var v)
        && !(v is JsonValue n && n.GetValueKind() == JsonValueKind.Number && n.GetValue<double>() == 0);

    // SSE events end on a blank line. A transport chunk can split a UTF-8 character, a CRLF, a field, or the middle of a tool argument.
    static async IAsyncEnumerable<JsonNode?> Events(Stream body, [EnumeratorCancellation] CancellationToken signal)
    {
        // reader.cancel() on abort: release a stream that does not watch the token.
        using var cancel = signal.Register(() => { try { body.Dispose(); } catch (Exception) { } });
        var decoder = new UTF8Encoding(false, true).GetDecoder();
        var buffer = new byte[16384];
        var chars = new char[16384 + 4];
        int size = 0;
        bool started = false, lastCR = false;
        string partial = "", data = "";
        try
        {
            while (true)
            {
                signal.ThrowIfCancellationRequested();
                int n;
                try { n = await Js.Await(body.ReadAsync(buffer, signal).AsTask()); }
                catch (ObjectDisposedException) { signal.ThrowIfCancellationRequested(); throw; }
                signal.ThrowIfCancellationRequested();
                if (n == 0) break;
                size += n;
                if (size > MaxBytes) throw new InvalidDataException("The model response was too large.");
                int count;
                try { count = decoder.GetChars(buffer, 0, n, chars, 0, false); }
                catch (DecoderFallbackException) { throw new InvalidDataException("The encoded data was not valid for encoding utf-8"); }
                var text = new string(chars, 0, count);
                // TextDecoder drops one leading byte order mark.
                if (!started && text.Length > 0) { started = true; if (text[0] == '﻿') text = text[1..]; }
                if (text.Length == 0) continue;
                if (lastCR && text[0] == '\n') text = text[1..];
                lastCR = text.EndsWith('\r');
                int start = 0;
                foreach (Match sep in Regex.Matches(text, "\r\n?|\n"))
                {
                    var line = partial + text[start..sep.Index];
                    partial = "";
                    start = sep.Index + sep.Length;
                    if (line.StartsWith("data:", StringComparison.Ordinal) || line == "data")
                        data += "\n" + (line.Length > 5 && line[5] == ' ' ? line[6..] : line.Length > 5 ? line[5..] : "");
                    else if (Regex.IsMatch(line, @"\Aevent:" + Js.Space + "*error" + Js.Space + @"*\z", RegexOptions.IgnoreCase))
                        throw Failed();
                    else if (line.Length == 0 && data.Length > 0)
                    {
                        signal.ThrowIfCancellationRequested();
                        if (Js.Trim(data) == "[DONE]") yield break;
                        yield return Parse(data);
                        data = "";
                    }
                }
                partial += text[start..];
            }
        }
        finally
        {
            // Do not wait for accounting frames, [DONE], or a remote disconnect.
            try { body.Dispose(); } catch (Exception) { }
        }
    }

    static void AppendTool(JsonObject call, JsonNode? node)
    {
        if (node is not JsonObject part || Set(part, "type")
            && !(IsString(part["type"]) && Str(part["type"]) == "function"))
            throw Unsupported();
        if (Set(part, "id"))
        {
            if (!IsString(part["id"]) || Str(call["id"]) is { Length: > 0 } known && known != Str(part["id"])) throw Unsupported();
            call["id"] = Str(part["id"]);
        }
        var fn = part["function"] ?? new JsonObject();
        if (fn is not JsonObject function) throw Invalid();
        foreach (var key in new[] { "name", "arguments" })
        {
            if (!Set(function, key)) continue;
            if (!IsString(function[key])) throw Invalid();
            call["function"]![key] = Str(call["function"]![key]) + Str(function[key]);
        }
        // Some providers require a signature on the tool in the next turn.
        if (Set(part, "extra_content")) call["extra_content"] = part["extra_content"]!.DeepClone();
    }

    /// <summary>
    /// readMessage(response, signal, onText, label): the assistant message, or null for a response without one (undefined).
    /// </summary>
    /// <remarks>
    /// In a stream, <c>onText</c> receives the accumulated text on each content chunk; only an explicit and
    /// consistent finish_reason closes the choice (a single tool call with JSON object arguments). Invalid, too large
    /// (1 MiB) or failed responses throw InvalidDataException with a generic message, without private model text.
    /// </remarks>
    public static async Task<JsonNode?> Read(HttpResponseMessage response, CancellationToken signal, Action<string>? onText = null,
        string label = "the model")
    {
        var type = response.Content.Headers.NonValidated.TryGetValues("Content-Type", out var raw) ? string.Join(",", raw) : "";
        if (!Regex.IsMatch(type, Js.Re(@"\A\s*text/event-stream\s*(?:;|\z)"), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return await ReadJson(response, label, signal);

        var reply = new JsonObject { ["role"] = "assistant", ["content"] = null };
        // One entry per tool call of the choice, by the index the provider streams.
        var calls = new SortedDictionary<int, JsonObject>();
        string? generation = null;
        await using var body = await response.Content.ReadAsStreamAsync(signal);
        await foreach (var node in Events(body, signal))
        {
            // for await over an async generator resumes each event in a later microtask, even from one buffered read:
            // a cancellation scheduled by the previous partial text wins before the next choice is consumed.
            await Task.Yield();
            signal.ThrowIfCancellationRequested();
            if (Accept(node, reply, calls, ref generation) is not { } accepted) continue; // usage only
            var (choice, delta) = accepted;
            if (LocalServices.Truthy(delta["content"])) onText?.Invoke(Str(reply["content"]));
            signal.ThrowIfCancellationRequested();

            // Even valid JSON may be followed by another tool, an error, or more arguments. Only an explicit, matching finish reason
            // commits the choice.
            if (!Set(choice, "finish_reason")) continue;
            return Commit(choice, reply, calls);
        }
        throw new InvalidDataException("The model response ended early.");
    }

    // A response that is not a stream: one JSON with choices[0].message, validated like the stream when it calls a tool.
    static async Task<JsonNode?> ReadJson(HttpResponseMessage response, string label, CancellationToken signal)
    {
        signal.ThrowIfCancellationRequested();
        JsonNode? result;
        try { result = Js.Parse(await Js.Await(Js.Utf8(response.Content, signal))); }
        catch (Exception)
        {
            signal.ThrowIfCancellationRequested();
            throw new InvalidDataException("Invalid response from " + label + ".");
        }
        signal.ThrowIfCancellationRequested();
        // result?.choices?.[0]?.message
        var choices = (result as JsonObject)?["choices"];
        var choice = choices is JsonArray list ? (list.Count > 0 ? list[0] : null) : (choices as JsonObject)?["0"];
        var message = (choice as JsonObject)?["message"];
        var calls = (message as JsonObject)?["tool_calls"];
        if (ChatClient.JsLength(calls) == 0) return message?.DeepClone();
        var root = (JsonObject)result!;
        var c = (JsonObject)choice!;
        var m = (JsonObject)message!;
        // Some compatible gateways omit finish_reason. An explicit failure or unfinished choice must not release a tool, even with
        // valid arguments.
        if (choices is not JsonArray { Count: 1 } || Set(root, "error") || IsString(root["type"]) && Str(root["type"]) == "error"
            || Set(c, "error") || NonZeroIndex(c) ||
            c.TryGetPropertyValue("finish_reason", out var finish) && !(IsString(finish) && Str(finish) == "tool_calls") ||
            Set(m, "error") || LocalServices.Truthy(m["refusal"]) || Set(m, "role")
                && !(IsString(m["role"]) && Str(m["role"]) == "assistant") ||
            Set(m, "function_call") || calls is not JsonArray)
            throw Invalid();
        return m.DeepClone();
    }

    // One stream event: validated and merged into the reply (text, reasoning, the tool call). Null for an event with no
    // choice (usage only); otherwise the choice and its delta.
    static (JsonObject choice, JsonObject delta)? Accept(JsonNode? node, JsonObject reply, SortedDictionary<int, JsonObject> calls,
        ref string? generation)
    {
        var chunk = node as JsonObject;
        if (chunk != null && (Set(chunk, "error") || IsString(chunk["type"]) && Str(chunk["type"]) == "error")) throw Failed();
        if (chunk?["choices"] is not JsonArray choices) throw Invalid();
        if (choices.Count == 0) return null;
        if (Set(chunk, "id"))
        {
            if (!IsString(chunk["id"])) throw Invalid();
            generation ??= Str(chunk["id"]);
            if (generation != Str(chunk["id"])) throw Invalid();
        }
        if (choices.Count != 1 || choices[0] is not JsonObject choice || Set(choice, "error") || NonZeroIndex(choice)) throw Invalid();
        var deltaNode = choice["delta"] ?? new JsonObject();
        if (deltaNode is not JsonObject delta || Set(choice, "message") || Set(delta, "error") || Set(delta, "function_call")
            || LocalServices.Truthy(delta["refusal"]) ||
            Set(delta, "role") && !(IsString(delta["role"]) && Str(delta["role"]) == "assistant"))
            throw Invalid();
        foreach (var key in new[] { "content", "reasoning", "reasoning_content" })
        {
            if (!Set(delta, key)) continue;
            if (!IsString(delta[key])) throw Invalid();
            reply[key] = (reply[key] is JsonNode existing ? Str(existing) : "") + Str(delta[key]);
        }
        if (Set(delta, "reasoning_details"))
        {
            if (delta["reasoning_details"] is not JsonArray details) throw Invalid();
            if (reply["reasoning_details"] is not JsonArray all) reply["reasoning_details"] = all = [];
            foreach (var detail in details) all.Add(detail?.DeepClone());
        }
        if (Set(delta, "tool_calls"))
        {
            if (delta["tool_calls"] is not JsonArray parts) throw Invalid();
            foreach (var part in parts)
            {
                // The index identifies the call across the streamed fragments (0 when a provider omits it).
                int index = part?["index"] is { } indexNode
                    ? indexNode is JsonValue v && v.TryGetValue<int>(out var n) && n >= 0 ? n : throw Unsupported()
                    : calls.Count == 0 ? 0 : calls.Keys.Last();
                if (!calls.TryGetValue(index, out var call))
                    calls[index] = call = new JsonObject { ["id"] = "", ["type"] = "function",
                        ["function"] = new JsonObject { ["name"] = "", ["arguments"] = "" } };
                AppendTool(call, part);
            }
        }
        return (choice, delta);
    }

    // An explicit finish_reason closes the choice: "tool_calls" with complete calls (JSON object arguments), or "stop".
    static JsonObject Commit(JsonObject choice, JsonObject reply, SortedDictionary<int, JsonObject> calls)
    {
        var reason = choice["finish_reason"];
        if (calls.Count > 0)
        {
            if (!(IsString(reason) && Str(reason) == "tool_calls")) throw Unsupported();
            var all = new JsonArray();
            foreach (var call in calls.Values)
            {
                if (Js.Trim(Str(call["id"])).Length == 0 || Js.Trim(Str(call["function"]!["name"])).Length == 0
                    || !IsObject(Parse(Str(call["function"]!["arguments"])))) throw Unsupported();
                all.Add(call);
            }
            reply["tool_calls"] = all;
        }
        else if (!(IsString(reason) && Str(reason) == "stop")) throw Invalid();
        return reply;
    }
}
