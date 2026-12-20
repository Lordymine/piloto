using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// What goes over the wire to Gemini compared with the generic fixture, with only the Windows-specific instructions as the difference
/// (block "gemini wire").
/// </summary>
internal static partial class Scenarios
{
    // The fixture is the generic wire; only the Windows-specific instructions differ.
    static JsonNode WindowsFixture(string path) => JsonNode.Parse(File.ReadAllText(path)
        .Replace("Use open with a listed app name, otherwise use OS search.",
            "Use open with any installed Windows app name. No visible icon is required.")
        // The Windows prompt also teaches alt+f4 and the function keys.
        // And the media keys.
        .Replace("arrows like down, meta, shift, alt.",
            "arrows like down, meta, shift, alt. On Windows, to close a window or app press alt+f4 (it acts on the active window; open " +
            "or click the app first if another one is active) instead of clicking its X button, and close a tab with primary+w; f1 to " +
                "f12 are available. To play, pause or skip music or video (YouTube, YouTube Music, Spotify), press playpause, nexttrack " +
                    "or prevtrack instead of clicking the player buttons; volumeup, volumedown and volumemute change the volume.")
        // The volume action (prompt, action list and its fields), declared here as the expected difference.
        .Replace("volumemute change the volume.",
            "volumemute change the volume. For the volume of the computer or of one app (the Windows volume mixer), use the volume " +
            "action: target master or an app name, level 0 to 100 or change like 10 or -10, mute true or false; without level, change or " +
                "mute it lists the apps with sound and the volume of each.")
        .Replace("\"record\",\"wait\"]", "\"record\",\"wait\",\"volume\"]")
        // The fetch action (prompt and action list); it adds no field.
        .Replace("mute it lists the apps with sound and the volume of each.",
            "mute it lists the apps with sound and the volume of each. To read a web page or any http(s) address, use fetch with the " +
            "URL in text: its readable text comes back as the result (public addresses only; nothing opens on screen).")
        .Replace("\"record\",\"wait\",\"volume\"]", "\"record\",\"wait\",\"volume\",\"fetch\"]")
        // The read_file action (prompt and action list); it adds no field either.
        .Replace("(public addresses only; nothing opens on screen).",
            "(public addresses only; nothing opens on screen). To read a local file or list a folder, use read_file with its full path in " +
            "text (or a JSON object with path and optional offset and limit for a range of lines); binary files are refused.")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\"]", "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\"]")
        // The write_file action (prompt and action list); no new field.
        .Replace("binary files are refused.",
            "Word, PowerPoint and Excel documents (.docx, .pptx, .xlsx) are read as text, other binary files are refused. " +
            "To write a small text file, use write_file with a JSON object in text holding the " +
            "full path and the content; it asks for confirmation.")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\"]")
        // The remember action (prompt and action list); no new field.
        .Replace("it asks for confirmation.",
            "it asks for confirmation. To keep a preference or fact for later sessions, use remember with the fact in text.")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\"]")
        // The forget action (action list now, prompt sentence after the web search one); no new field.
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\"]")
        // The forget prompt sentence.
        .Replace("use remember with the fact in text.",
            "use remember with the fact in text. To drop a fact you kept, use forget with the fact in text.")
        // The web_search action (prompt and action list); no new field.
        .Replace("use forget with the fact in text.",
            "use forget with the fact in text. To search the web, use web_search with the query in text; titles and links " +
            "come back as the result.")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\"]")
        // The clipboard action (prompt and action list); no new field.
        .Replace("titles and links come back as the result.",
            "titles and links come back as the result. To copy text to the clipboard, use clipboard with it in text; without " +
            "text it returns what is copied.")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\"]")
        // The focus_window action (prompt and action list); no new field.
        .Replace("without text it returns what is copied.",
            "without text it returns what is copied. To bring an already open window to the front, use focus_window with " +
            "part of its title in text instead of opening the app again; without text it lists the open windows.")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\"]")
        // The open_url action (prompt and action list); no new field.
        .Replace("without text it lists the open windows.",
            "without text it lists the open windows. To open a web address in the browser, use open_url with " +
            "the http(s) URL in text.")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\"]")
        // The edit_file action (prompt and action list); no new field.
        .Replace("the http(s) URL in text.",
            "the http(s) URL in text. To change a small part of a text file, use edit_file with a JSON object in text holding the " +
            "full path, the exact old text and the new one; it asks for confirmation and the old text must appear once.")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\"]")
        // The find_files action (prompt and action list); no new field.
        .Replace("it asks for confirmation and the old text must appear once.", "it asks for confirmation and the old text must appear once. To find files under a folder, use find_files with a JSON object in text holding the full path and a name pattern like *.cs.")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\",\"find_files\"]")
        // The search_text action (prompt and action list); no new field.
        .Replace("use find_files with a JSON object in text holding the full path and a name pattern like *.cs.",
            "use find_files with a JSON object in text holding the full path and a name pattern like *.cs. To find where a text " +
            "appears, use search_text with a JSON object in text holding the full folder path and the query (optionally a file " +
            "name pattern like *.cs).")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\",\"find_files\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\",\"find_files\",\"search_text\"]")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\",\"find_files\",\"search_text\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\",\"find_files\",\"search_text\",\"render\"]")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\",\"find_files\",\"search_text\",\"render\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\",\"find_files\",\"search_text\",\"render\",\"browser\"]")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\",\"find_files\",\"search_text\",\"render\",\"browser\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\",\"find_files\",\"search_text\",\"render\",\"browser\",\"open_path\"]")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\",\"find_files\",\"search_text\",\"render\",\"browser\",\"open_path\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\",\"find_files\",\"search_text\",\"render\",\"browser\",\"open_path\",\"download\"]")
        .Replace("\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\",\"find_files\",\"search_text\",\"render\",\"browser\",\"open_path\",\"download\"]",
            "\"record\",\"wait\",\"volume\",\"fetch\",\"read_file\",\"write_file\",\"remember\",\"forget\",\"web_search\",\"clipboard\",\"focus_window\",\"open_url\",\"edit_file\",\"find_files\",\"search_text\",\"render\",\"browser\",\"open_path\",\"download\",\"mcp\"]")
        // The wait prompt sentence (the action and its field already exist).
        .Replace("(optionally a file name pattern like *.cs).",
            "(optionally a file name pattern like *.cs). To wait for an app or a window, use wait with part of its title in " +
            "text (seconds is the limit, 10 by default); without text it waits the seconds (400 ms by default).")
        // The render prompt sentence (the action and its field already exist).
        .Replace("without text it waits the seconds (400 ms by default).",
            "without text it waits the seconds (400 ms by default). To read a page after its scripts ran (a modern site), " +
            "use render with the http(s) URL in text; it returns the readable text of the rendered page without showing " +
            "anything on screen.")
        // The browser prompt sentence (the action and its field already exist).
        .Replace("anything on screen.",
            "anything on screen. To click, fill or read a specific part of a page, use browser with a JSON object in " +
            "text holding the http(s) URL and an optional script (JavaScript run on the page; its value is returned). " +
            "The page stays open between calls: omit the url to act on the same page, and pass close: true to close it. " +
            "It shows nothing on screen. To show a file or a folder with its usual app (an image, a PDF…), use " +
            "open_path with its full path in text; programs and scripts are refused. To save a file from a public " +
            "address (an image, a PDF…), use download with a JSON object in text holding the http(s) URL and the full " +
            "path of the file. To use the MCP servers the user configured, use mcp with a JSON object in text: " +
            "{\\\"list\\\":true} shows them, {\\\"server\\\":\\\"name\\\"} shows its tools (or its resources with " +
            "\\\"resources\\\":true, its prompts with \\\"prompts\\\":true), {\\\"server\\\":\\\"name\\\",\\\"resource\\\":\\\"uri\\\"} " +
            "reads a resource, {\\\"server\\\":\\\"name\\\",\\\"prompt\\\":\\\"name\\\",\\\"arguments\\\":{}} fills a prompt and " +
            "{\\\"server\\\":\\\"name\\\",\\\"tool\\\":\\\"name\\\",\\\"arguments\\\":{}} calls a tool.")
        // The authorize sentence (no new action or field).
        .Replace("calls a tool.",
            "calls a tool. A server that needs a login answers 401: sign in with the mcp action, the server and authorize true " +
            "(the browser opens once).")
        .Replace("\"description\":\"Recording length, 1–15 seconds\"}", "\"description\":\"Recording length (1–15 s) or how long to wait (1–30 s)\"}" +
            ""","target":{"type":"string","description":"volume: master or an app name (chrome, spotify, discord); omit for master."},"level":{"type":"integer","minimum":0,"maximum":100,"description":"volume: new level in percent."},"change":{"type":"integer","minimum":-100,"maximum":100,"description":"volume: relative change in percent, like 10 or -10."},"mute":{"type":"boolean","description":"volume: true mutes, false unmutes."}""")
        // The delegate action (prompt and action list); no new field.
        .Replace("the browser opens once).",
            "the browser opens once). To research something without touching the computer, use delegate with the task in text: a " +
            "read-only sub-agent searches and reads (the web, files, folders, a hidden browser) and its answer comes " +
            "back as the result. A JSON object in text may name a role, research or review, a name to keep the same " +
            "sub-agent for later tasks, and act true to let it change the computer (with the same confirmations).")
        .Replace("\"download\",\"mcp\"]", "\"download\",\"mcp\",\"delegate\"]")
        .Replace(
            "Literal typing, label, shortcut or app name: calendar, mail, calculator, notes, files, browser, settings, music, camera, " +
            "spotify, chrome, slack, textedit, notepad, desktop, downloads, documents, pictures, videos",
                "Literal typing, label, shortcut, any installed Windows app name without arguments, the URL/file path of fetch, read_file and open_path, or the JSON of write_file and edit_file."))!;
    static void WireTests()
    {
        var fixtures = WindowsFixture("tests/fixtures/gemini-wire.json").AsArray();
        foreach (bool direct in new[] { true, false })
        {
            var w = new GeminiWire(direct, direct ? "fake+key" : "sk-or-test", direct ? "gemini-4-live" : "google/gemini-3.8-live", "pt");
            var f = fixtures[direct ? 0 : 1]!;
            void Same(string name, object? value) =>
                Check(JsonNode.DeepEquals(f[name], JsonSerializer.SerializeToNode(value)), name + " / " + direct);
            Same("url", w.Endpoint.AbsoluteUri); Same("headers", w.Headers); Same("rate", w.Rate);
            Same("initial", w.Setup()); Same("setup", w.Setup("resume"));
            Same("audio", w.Audio("AQI=")); Same("image", w.Image("abc")); Same("text", w.Text("Olá", "abc"));
            var results = JsonSerializer.SerializeToNode(new[] { "a", "b"
                }.Select(id => new { id, name = "desktop", response = new { output = "ok" } }))!.AsArray();
            Same("results", w.Results(results, "abc")); Same("finished", w.Results(results, null, true));
            foreach (var pair in f["events"]!.AsArray())
                Check(JsonNode.DeepEquals(w.Read(pair!["input"]!.AsObject()), pair["output"]), "event " + pair["input"]);
            // The Gemini constructor rejects a missing or mixed-up key.
            foreach (var bad in new[] { "", direct ? "sk-or-wrong" : "google" })
            {
                Exception? error = null;
                try
                {
                    _ = new Gemini(bad, new ChatCallbacks { Provider = direct ? "gemini" : "routerlive", Model = direct ? "gemini-4-live"
                        : "google/gemini-3.8-live" }, (_, _) => throw new InvalidOperationException());
                }
                catch (Exception e) { error = e; }
                Check(error?.Message == (direct ? "Add a Google Gemini API key in Settings." : "Add an OpenRouter API key in Settings."),
                    "wrong key rejected");
            }
        }
    }
}
