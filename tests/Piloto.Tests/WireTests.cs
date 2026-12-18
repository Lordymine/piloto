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
        .Replace("\"description\":\"Recording length, 1–15 seconds\"}", "\"description\":\"Recording length, 1–15 seconds\"}" +
            ""","target":{"type":"string","description":"volume: master or an app name (chrome, spotify, discord); omit for master."},"level":{"type":"integer","minimum":0,"maximum":100,"description":"volume: new level in percent."},"change":{"type":"integer","minimum":-100,"maximum":100,"description":"volume: relative change in percent, like 10 or -10."},"mute":{"type":"boolean","description":"volume: true mutes, false unmutes."}""")
        .Replace(
            "Literal typing, label, shortcut or app name: calendar, mail, calculator, notes, files, browser, settings, music, camera, " +
            "spotify, chrome, slack, textedit, notepad, desktop, downloads, documents, pictures, videos",
                "Literal typing, label, shortcut or any installed Windows app name without arguments."))!;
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
