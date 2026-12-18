// The Portuguese preview commands work only in the bar; model clients use the standard commands.match.
using System.Text.Json;
using Piloto.Actions;
using Piloto.Local;
using Piloto.Models;
using Piloto.Compat;
using Piloto.Voice;
using Piloto.App;
namespace Piloto.Tests;
/// <summary>
/// The Portuguese preview commands work only in the bar; the model clients use the standard commands.match.
/// </summary>
internal static partial class Scenarios
{
    static readonly string[] LocalLines = ["Scroll down.", "Um pouco mais.", "Digite teste."];
    static async Task LocalCommandClients()
    {
        // Vercel and LocalVision: only the English scroll runs locally; the rest asks for the screen (the model path).
        foreach (var kind in new[] { "vercel", "local" })
            foreach (var line in LocalLines[1..])
            {
                var lines = new Queue<string>([LocalLines[0], line]);
                var steps = new List<Step>();
                int framed = 0;
                var errors = new List<string>();
                var cb = new ChatCallbacks
                {
                    Model = "vision",
                    Error = e => errors.Add(e),
                    Frame = () => { framed++; throw new InvalidOperationException("frame"); },
                    Act = (batch, localOnly) => { steps.Add(batch[0]); return Task.FromResult(""); },
                };
                int model = 0;
                ChatRequest whisper = (url, _, _, _, _, _) =>
                {
                    if (!url.EndsWith("/inference", StringComparison.Ordinal)) { model++; throw new HttpRequestException("model"); }
                    return Task.FromResult(new HttpResponseMessage { Content =
                        new StringContent(JsonSerializer.Serialize(new { text = lines.Dequeue() }), System.Text.Encoding.UTF8,
                        "application/json") });
                };
                await Serial(async () =>
                {
                    if (kind == "vercel")
                    {
                        var c = new VercelClient("", cb, whisper);
                        for (int i = 0; i < 2; i++) await c.Ask(null, Clip);
                    }
                    else { var c = new LocalVision(cb, whisper); for (int i = 0; i < 2; i++) await c.Ask(null, Clip, null); }
                });
                // Locally transcribed speech also runs the Portuguese forms locally, no model turn.
                Step expected = line == "Um pouco mais." ? new Step("scroll", dy: 200) : new Step("type", "teste");
                Check(steps.SequenceEqual([new Step("scroll", dy: 600), expected]) && framed + model == 0 && errors.Count == 0
                    && lines.Count == 0, $"{kind} '{line}': the Portuguese form runs locally ({string.Join(",", steps)}; frames " +
                    $"{framed}, model {model}; {string.Join(";", errors)})");
            }
        // Pointing: the clients resolve the target like the bar does; the Portuguese forms stay in the bar.
        Check(Piloto.Actions.Map.PointTarget("Destaque o botão Exportar", "auto", strict: true) == null
            && Piloto.Actions.Map.PointTarget("Destaque o botão Exportar", "auto", strict: false) != null
            && Piloto.Actions.Map.PointTarget("Point to a button", "auto", strict: true)?.Label == "a button", "strict pointing");
        Check(Piloto.Actions.Map.PointTarget("Highlight A Team", "auto", strict: false)?.Label == "A Team"
            && Piloto.Actions.Map.PointTarget("Destaque o botão Salvar", "auto", strict: false)?.Label == "botão Salvar",
            "Portuguese articles only after Portuguese prefixes");
        // Subscription with local Whisper: the Portuguese navigation forms also run locally.
        foreach (var lines in new[] { new[] { "Role para baixo." }, new[] { "Scroll down.", "Um pouco mais." } })
            await Serial(async () =>
            {
                var (bot, server, events, _, _) = WithWhisper(n => Task.FromResult(lines[n - 1]));
                foreach (var _ in lines) { await bot.Ask(null, "data:audio/wav;base64,AA=="); await Ticks(); }
                var acted = events.OfType<Step[]>().ToArray();
                Check(acted.Length == lines.Length && !server.Messages.Any(m => (string?)m["method"] == "turn/start"),
                    "subscription runs the Portuguese form locally: " + string.Join(" / ", lines));
            });
    }
}
/// <summary>
/// JSON.parse keeps the last duplicate key, and so do model replies with repeated keys (block "json last wins").
/// </summary>
internal static partial class Scenarios
{
    // JSON.parse keeps the last duplicate key; model replies with repeated keys still parse.
    static async Task JsonLastWins()
    {
        var node = Js.Parse("""{"a":1,"b":{"c":"x","c":"y"},"a":[2]}""")!;
        Check(node["a"]!.ToJsonString() == "[2]" && (string?)node["b"]!["c"] == "y" && node.AsObject().Count == 2, "last value wins");
        Check(Js.Parse("null") == null && Js.Parse(" 5 ")!.ToJsonString() == "5", "scalars");
        // JSON.parse keeps a lone surrogate; two deltas that split a pair join into one character.
        Check((string?)Js.Parse("\"\\ud800\"") == "\ud800" && (string?)Js.Parse("\"a\\n\\u0041\"") == "a\nA", "lone surrogate and escapes");
        var split = new LiveBody();
        using (var splitResponse = Sse(split))
        {
            var reading = ChatStream.Read(splitResponse, default);
            split.Send("data: {\"choices\":[{\"delta\":{\"content\":\"\\ud83d\"}}]}\n\n");
            split.Send("data: {\"choices\":[{\"delta\":{\"content\":\"\\ude00\"},\"finish_reason\":\"stop\"}]}\n\n");
            var joined = (await reading.WaitAsync(TimeSpan.FromSeconds(2)))!;
            Check((string?)joined["content"] == "😀", "split surrogate pair: " + joined.ToJsonString());
        }
        var order = Js.Parse("""{"a":1,"b":2,"a":3}""")!.AsObject();
        Check(string.Join(",", order.Select(p => p.Key)) == "a,b" && (int?)order["a"] == 3, "a repeated key keeps its first position");
        // Deep nesting fails cleanly instead of ending the process (Fable R5-R1).
        foreach (var (open, close) in new[] { ("[", "]"), ("{\"a\":", "}") })
            foreach (var depth in new[] { Js.MaxDepth, 2000, 4096 })
            {
                var deep = string.Concat(Enumerable.Repeat(open, depth)) + "0" + string.Concat(Enumerable.Repeat(close, depth));
                try
                {
                    var nested = Js.Parse(deep);
                    Check(depth <= Js.MaxDepth && Js.Stringify(nested!).Length > 0, "deep accepted " + depth);
                }
                catch (System.Text.Json.JsonException) { Check(depth > Js.MaxDepth, "deep rejected cleanly " + depth); }
            }
        var body = new LiveBody();
        using var response = Sse(body);
        var read = ChatStream.Read(response, default);
        body.Send("data: {\"choices\":[{\"delta\":{\"content\":\"a\",\"content\":\"b\"},\"finish_reason\":\"stop\"}]}\n\n");
        var result = (await read.WaitAsync(TimeSpan.FromSeconds(2)))!;
        Check(result.ToJsonString().Contains("\"b\"") && !result.ToJsonString().Contains("\"a\""),
            "stream with a repeated key: " + result.ToJsonString());
    }
}
/// <summary>
/// The tolerances compare logical pixels (DIPs) at 100, 150 and 200 % scale (block "logical scales").
/// </summary>
internal static partial class Scenarios
{
    // Tolerances compare DIPs like screen.getCursorScreenPoint(); 12 physical pixels are
    // 12, 8 and 6 logical ones at 100, 150 and 200 %, and a display's origin never moves.
    static Task LogicalScales()
    {
        foreach (var (dpi, expected) in new[] { (96u, 12), (144u, 8), (192u, 6) })
        {
            var origin = new Point(2560, 0);
            var a = Piloto.Desktop.PointerPosition.LogicalPoint(new Point(2560 + 600, 300), origin, dpi);
            var b = Piloto.Desktop.PointerPosition.LogicalPoint(new Point(2560 + 612, 300), origin, dpi);
            Check(b.X - a.X == expected && Piloto.Desktop.PointerPosition.LogicalPoint(origin, origin, dpi) == origin, "scale " + dpi);
            // standard tolerance 10 px: 12 physical pixels are a takeover at 100 %, not at 150 % or 200 %.
            Check(InputGuard.Moved("standard", a, b) == (expected > 10), "tolerance at " + dpi);
        }
        return Task.CompletedTask;
    }
}
/// <summary>
/// trim() removes U+FEFF, so a pasted local command stays local (block "bom local").
/// </summary>
internal static partial class Scenarios
{
    // trim() removes U+FEFF, so a pasted local command stays local and never reaches a model.
    static Task BomLocal()
    {
        var typed = StepRules.Local("﻿type conteúdo privado", "auto");
        Check(typed is { action: "type", text: "conteúdo privado" }, "BOM type: " + typed);
        Check(StepRules.Local("﻿scroll down﻿", "auto") is { action: "scroll", dy: 600 }, "BOM scroll");
        Check(new LocalCommands().Match("﻿Scroll down.", "en", extras: false) is { action: "scroll" }, "BOM in client shortcuts");
        // \s of JavaScript inside a command: U+FEFF is a space, U+0085 is not.
        Check(StepRules.Local("scroll\uFEFFdown", "auto") is { action: "scroll", dy: 600 }, "inner BOM scroll");
        Check(StepRules.Local("scroll\u0085down", "auto") is null, "NEL is not a space");
        Check(StepRules.Local("press ctrl+\uFEFFa", "auto") is { action: "press" }, "inner BOM chord");
        Check(new LocalCommands().Match("click\u0085.", "auto", extras: true) is null, "NEL is not trimmed into a local click");
        foreach (var english in new[] { "clíck", "doubleclick", "rightclick", "dóuble click", "click\u0085." }) Check(
            new LocalCommands().Match(english, "auto", extras: true) is null, "only Portuguese is added: " + english);
        foreach (var portuguese in new[] { "role para baixo", "clique duplo", "digite Olá", "abra a calculadora", "voltar", "avançar",
            "selecionar tudo", "copiar seleção", "negrito", "itálico", "ir para o topo", "alternar aplicativos", "clique.", "nova aba!",
            "aba 3", "gravar 5", "legenda Olá", "capturar tela" }) Check(
            new LocalCommands().Match(portuguese, "auto", extras: true) is not null, "Portuguese: " + portuguese);
        // Pointing, quick phrases and the bar use the same trim.
        Check(Piloto.Actions.Map.PointTarget("\uFEFFpoint to the Save button", "auto", strict: true)?.Label == "Save button", "BOM point");
        Check(StepRules.Local("scroll down\uFEFF.", "auto") is { action: "scroll" }, "BOM before the period");
        Check(Js.Trim("\uFEFF").Length == 0 && Js.Trim("\u0085").Length == 1 && BarStyle.Action("\uFEFF", true) != BarStyle.Glyph.Send
            && BarStyle.Action("\u0085", true) == BarStyle.Glyph.Send, "bar emptiness like input.value.trim()");
        return Task.CompletedTask;
    }
}
/// <summary>
/// Text as in JavaScript, JSON.parse of the arguments, gateway URLs, media
/// keys and the click target (block "js text").
/// </summary>
internal static partial class Scenarios
{
    // "" + value as in JavaScript.
    static Task JsText()
    {
        foreach (var (json, text) in new[] { ("7", "7"), ("null", "null"), ("[1,[2,3]]", "1,2,3"), ("[{}]", "[object Object]"),
            ("1e-7", "1e-7"), ("0.000001", "0.000001"),
            ("1e21", "1e+21"), ("123456789012345680000", "123456789012345680000"), ("0.1", "0.1"), ("-2.5", "-2.5"), ("true", "true"),
                ("[null,1]", ",1"), ("\"a\"", "a") })
            Check(Js.ToText(Js.Parse(json)) == text, json + " → " + Js.ToText(Js.Parse(json)));
        Check(Js.StrictEquals(true, Js.Parse("9007199254740992"), true, Js.Parse("9007199254740993"))
            && !Js.StrictEquals(true, Js.Parse("\"7\""), true, Js.Parse("7"))
            && !Js.StrictEquals(true, Js.Parse("{}"), true, Js.Parse("{}")) && !Js.StrictEquals(true, null, false, null),
                "strict equality");
        Check(Js.DeepStrictEquals(Js.Parse("""[{"action":"scroll","dy":600}]"""),
            Js.Parse("""[{"dy":600.00000000000001,"action":"scroll"}]"""))
            && !Js.DeepStrictEquals(Js.Parse("""{"x":-0}"""), Js.Parse("""{"x":0}"""))
                && !Js.DeepStrictEquals(Js.Parse("""{"x":1}"""), Js.Parse("""{"x":1,"y":2}""")), "deep strict equality");
        // JSON.parse(arguments) on any JSON value: text conversion first, every failure a JsonException.
        Check(Js.ParseValue(true, Js.Parse("[\"{\\\"a\\\":1}\"]"))?["a"]?.GetValue<int>() == 1 && Js.ParseValue(true, null) == null
            && Js.ParseValue(true, Js.Parse("7"))?.ToJsonString() == "7"
            && Throws<System.Text.Json.JsonException>(() => Js.ParseValue(true, Js.Parse("{\"toString\":1}")))
                && Throws<System.Text.Json.JsonException>(() => Js.ParseValue(false, null)), "parse value");
        Check(string.Concat(Executor.Chunks("a\ud800b😀c", 2)) == "a\ud800b😀c" && Executor.Chunks("😀😀😀", 2).Count() == 2,
            "type keeps lone surrogates and pairs");
        var typed = StepRules.Validate(Js.Parse("[{\"action\":\"type\",\"text\":\"a\\ud800b\"}]"));
        Check(StepRules.Validate(StepRules.Nodes(typed))[0].text == "a\ud800b",
            "the executor revalidates without a UTF-8 round trip");
        Check(System.Text.RegularExpressions.Regex.IsMatch("\uFEFF", Js.Re(@"\A[\s,]\z"))
            && !System.Text.RegularExpressions.Regex.IsMatch("\u0085", Js.Re(@"\A[\s,]\z")) && Js.Re(@"[\s\S]") == @"[\s\S]",
            "Js.Re inside classes");
        Check(Js.Lower("İstanbul") == "i\u0307stanbul" && Js.Lower("ΟΣ") == "ος" && Js.Lower("ΣΑ") == "σα"
            && Js.Lower("Α\u0301Σ") == "α\u0301ς"
            && Js.Lower("ΟΣ\u0301Α") == "οσ\u0301α" && Js.Lower("\U00010400") == "\U00010428" && Js.Lower("a\ud800B") == "a\ud800b",
                "toLowerCase");
        Check(GatewayUrl.Normalize("https://:@gateway.example.com/v1") == GatewayUrl.Normalize("https://gateway.example.com/v1")
            && Throws<ArgumentException>(() => GatewayUrl.Normalize("https://::@gateway.example.com/v1"))
            && Throws<ArgumentException>(() => GatewayUrl.Normalize("https://gateway.example.com/te\uFEFFnant")),
            "gateway origin");
        Check(GatewayUrl.Normalize("https://exämple.com/v1") == "https://xn--exmple-cua.com/v1",
            "IDN origin in punycode (N13-5): " + GatewayUrl.Normalize("https://exämple.com/v1"));
        Check(StepRules.Local("scroll down\ud800", "auto") is null
            && new LocalCommands().Match("scroll down\ud800", "auto", extras: true) is null,
            "a lone surrogate is no local command and no exception (N13-3)");
        Check(new LocalCommands().Match("scroll para baixo", "auto", extras: true) is { action: "scroll" }, "hybrid preview form (RG-6)");
        Check(!StepRules.IsChord("bac\u212Aspace") && StepRules.IsChord("backspace"), "JS /i never folds Kelvin K into k (B3)");
        Check(StepRules.IsChord("ctrl\u00A0+\u00A0t")
            && new LocalCommands().Match("press primary + .", "auto", extras: true) is { action: "press" },
            "ECMAScript spaces stay valid around +");
        Check(Js.Lower("Α·Σ") == "α·ς" && Js.Lower("ΟΣ·Α") == "οσ·α", "Case_Ignorable middle dot in Final_Sigma");
        Check(Piloto.Actions.Map.Clean("Send\U000E0001") == "" && Piloto.Actions.Map.Clean("Send") == "Send",
            "a supplementary format character is refused");
        Check(Js.SetKey(Js.Parse("\"\\ud800\"")) != Js.SetKey(Js.Parse("\"\\ud801\""))
            && Js.SetKey(Js.Parse("1")) == Js.SetKey(Js.Parse("1.0")) && Js.SetKey(Js.Parse("\"1\"")) != Js.SetKey(Js.Parse("1")),
            "Set ids keep lone surrogates apart");
        Check(Piloto.Actions.Map.Clean("\u017Fecret") == "" && Piloto.Actions.Map.Clean("pa\u017F\u017Fword") == ""
            && Piloto.Actions.Map.Clean("\u017Fk-abc") == "", "/iu folds long s into s");
        Check(Piloto.Actions.Map.PointTarget("指出保存\U000E0001按钮", "zh", strict: true) is null,
            "zh target with a supplementary format character");
        Check(Js.Lower("Α\uA7F1Σ") == "α\uA7F1ς", "Unicode 17 modifier capital S in Final_Sigma");
        Check(Js.Lower("Α\u1ACFΣ") == "α\u1ACFς" && Js.Lower("ΑΣ\u1ACF") == "ας\u1ACF", "Unicode 17 tables for Final_Sigma");
        Check(!CloudSpeech.Usable("\uFEFF") && !CloudSpeech.Usable("\u0085") && CloudSpeech.Usable(" gsk_x ")
            && CloudSpeech.Effective("\uFEFFgsk_x ") == "gsk_x", "one Groq key rule");
        Check(Js.Stringify(Js.Parse("{\"id\":\"\\ud800\",\"t\":\"a\\n\\u0001é\"}")) == "{\"id\":\"\\ud800\",\"t\":\"a\\n\\u0001é\"}"
            && Js.Stringify(Js.Parse("{\"id\":\"\\ud801\"}")) != Js.Stringify(Js.Parse("{\"id\":\"\\ud800\"}")),
            "RPC ids keep lone surrogates on the wire");
        Check(Js.Stringify(new { id = 1, method = "turn/interrupt", @params = new { turnId = "\ud800" }
            }) == "{\"id\":1,\"method\":\"turn/interrupt\",\"params\":{\"turnId\":\"\\ud800\"}}",
            "anonymous RPC envelopes keep lone surrogates");
        Check(Js.Stringify(Js.Parse("[-0,1.0,1e400,{\"b\":1,\"2\":2,\"1\":3}]")) == "[0,1,null,{\"1\":3,\"2\":2,\"b\":1}]",
            "JSON.stringify numbers and index keys");
        Check(Piloto.Models.LocalServices.StudioId("\U00016EBBmodel") && !Piloto.Models.LocalServices.StudioId("\ud800model"),
            "Studio ids with Unicode 17 letters");
        Check(Js.Stringify(new System.Text.Json.Nodes.JsonArray(System.Text.Json.Nodes.JsonValue.Create(double.PositiveInfinity),
            System.Text.Json.Nodes.JsonValue.Create(double.NaN))) == "[null,null]", "typed non-finite numbers in memory");
        Check(Js.Stringify(Js.ToNode(new { text = "a\ud800b" })) == "{\"text\":\"a\\ud800b\"}",
            "in-memory protocol nodes keep lone surrogates");
        Check(Piloto.Desktop.WindowsApps.Find([new WindowsApp("Editor.exe", "a", "Iniciar"), new WindowsApp("Editor", "b", "Iniciar")],
            "Editor.exe") is [{ Id: "a" }], "a literal .exe title keeps its identity");
        Check(Piloto.Desktop.WindowsApps.Find([new WindowsApp("Editor", "b", "Iniciar")], "Editor.exe", out var exeLiteral).Length == 1
            && !exeLiteral && Piloto.Desktop.WindowsApps.Find([new WindowsApp("Editor", "b", "Iniciar")], "editor", out var titleLiteral)
            .Length == 1 && titleLiteral, "fallback matches are told from literal titles");
        Check(StepRules.Validate(StepRules.Nodes([new Step("wait", w: double.PositiveInfinity, seconds: 1)])) is [{ action: "wait" }],
            "a non-finite ignored field survives revalidation");
        Check(StepRules.IsChord("alt+f4") && StepRules.IsChord("f5") && StepRules.IsChord("ctrl+shift+f12") && !StepRules.IsChord("f13")
            && !StepRules.IsChord("alt+f0"), "function keys f1-f12 in chords");
        Check(!Piloto.Actions.StepGuard.NeedsReview(new Step("press", "alt+f4"))
            && Piloto.Actions.StepGuard.NeedsReview(new Step("press", "alt+f5")), "alt+f4 runs without confirmation");
        {
            var sent = new List<byte[]>();
            Piloto.Desktop.Native.Recorder = input => { sent.Add(input.ToArray()); return 1; };
            try { Piloto.Desktop.Native.Press("alt+f4"); } finally { Piloto.Desktop.Native.Recorder = null; }
            // KEYBDINPUT: wVk at offset 8; alt (0x12) down, F4 (0x73) down and up, alt up.
            var vks = sent.Where(b => BitConverter.ToUInt32(b, 0) == 1).Select(b => BitConverter.ToUInt16(b, 8)).ToArray();
            Check(vks.Contains((ushort)0x12) && vks.Contains((ushort)0x73),
                "alt+f4 sends VK_MENU and VK_F4: " + string.Join(",", vks));
        }
        using (var prompt = typeof(BarWindow).Assembly.GetManifestResourceStream("piloto.liveprompt")!)
            Check(DesktopCommands.WindowsPrompt(prompt).Contains("alt+f4"), "the model is told to close windows with alt+f4");
        // The bar says which transcriber works; "Transcribing locally…" only when it really is local.
        var gemini = new Dictionary<string, string> { ["name"] = "Google Gemini" };
        Check(new ChatCallbacks { CloudTranscribe = (_, _, _) => Task.FromResult(""), CloudName = "Google Gemini"
            }.TranscribingStatus == Piloto.Infrastructure.I18n.Tr("Transcribing with {name}…", gemini)
            && Piloto.Infrastructure.I18n.Translate("pt", "Transcribing with {name}…", gemini) == "Transcrevendo no Google Gemini…"
            && new ChatCallbacks().TranscribingStatus == "Transcribing locally…",
                "the transcribing status names the cloud transcriber");
        // Media keys are valid presses and reach Windows as extended VK_MEDIA_* keys.
        Check(StepRules.IsChord("playpause") && StepRules.IsChord("nexttrack") && StepRules.IsChord("prevtrack")
            && StepRules.IsChord("volumemute") && !StepRules.IsChord("playpauses"), "media keys in chords");
        {
            var sent = new List<byte[]>();
            Piloto.Desktop.Native.Recorder = input => { sent.Add(input.ToArray()); return 1; };
            try
            {
                Piloto.Desktop.Native.Press("playpause");
                Piloto.Desktop.Native.Press("nexttrack");
            }
            finally { Piloto.Desktop.Native.Recorder = null; }
            var keys = sent.Select(b => (Vk: BitConverter.ToUInt16(b, 8), Flags: BitConverter.ToUInt32(b, 12))).ToArray();
            Check(keys.Length == 4 && keys[0] == (0xB3, 1u) && keys[1] == (0xB3, 3u) && keys[2] == (0xB0, 1u) && keys[3] == (0xB0, 3u),
                "playpause and nexttrack send extended media keys");
        }
        using (var prompt = typeof(BarWindow).Assembly.GetManifestResourceStream("piloto.liveprompt")!)
            Check(DesktopCommands.WindowsPrompt(prompt).Contains("press playpause"),
                "the model is told to use media keys for players");
        // A media key has no on-screen target: no review, so no whole-frame comparison that a playing video always fails.
        Check(!Piloto.Actions.StepGuard.NeedsReview(new Step("press", "playpause"))
            && !Piloto.Actions.StepGuard.NeedsReview(new Step("press", "nexttrack"))
            && Piloto.Actions.StepGuard.IsMediaKey(new Step("press", "playpause"))
                && !Piloto.Actions.StepGuard.IsMediaKey(new Step("press", "space")), "media keys skip the target check");
        // The target check of a click looks at the target itself; a clock or progress bar beside it does not stop it.
        {
            using var before = new Bitmap(1000, 1000);
            using (var g = Graphics.FromImage(before)) { g.Clear(Color.Black); g.FillRectangle(Brushes.White, 490, 490, 20, 20); }
            var review = Piloto.Actions.Review.Capture(before, new Step("click", x: 500, y: 500));
            Bitmap Changed(Action<Graphics> paint)
            {
                var b = (Bitmap)before.Clone();
                using var g = Graphics.FromImage(b);
                paint(g);
                return b;
            }
            using var clock = Changed(g => g.FillRectangle(Brushes.White, 540, 480, 30, 12));
            using var target = Changed(g => g.FillRectangle(Brushes.Red, 490, 490, 20, 20));
            using var page = Changed(g => g.Clear(Color.Gray));
            Check(review.Matches(before) && review.Matches(clock), "a change beside the target lets the click run");
            Check(!review.Matches(target) && !review.Matches(page), "a changed target or page still stops the click");
        }
        {
            var (same, changed) = PointerPatchCheck();
            Check(same && !changed, "the review comparison ignores the user's pointer but still catches a changed target");
            Check(new LocalCommands().Match("Abre o Google Chrome.", "auto", extras: true) is { action: "open", text: "chrome" }
            && new LocalCommands().Match("Abra o Google Chrome.", "auto", extras: true) is { action: "open", text: "chrome" },
            "abre/abra open apps locally");
            {
            bool saved = Piloto.Actions.StepGuard.Confirm;
            try
            {
                Piloto.Actions.StepGuard.Confirm = false;
                bool off = !Piloto.Actions.StepGuard.RequiresApproval(new Step("click", x: 1, y: 1))
                    && !Piloto.Actions.StepGuard.RequiresApproval(new Step("type", "x"))
                    && Piloto.Actions.StepGuard.NeedsReview(new Step("click", x: 1, y: 1));
                Piloto.Actions.StepGuard.Confirm = true;
                Check(off && Piloto.Actions.StepGuard.RequiresApproval(new Step("click", x: 1, y: 1)),
                    "confirmations can be turned off (approval only; the review classification stays) and are on by default");
                Check(Piloto.Models.LocalServices.Cleaned("Thank you.") == "" && Piloto.Models.LocalServices.Cleaned("[Music]") == ""
                && Piloto.Models.LocalServices.Cleaned("Abre o Google Chrome.") == "Abre o Google Chrome",
                "built-in Whisper shares the noise filter");
                Check(ActionService.RecoveryText(new Piloto.Actions.PausedException("Paused · The target changed. Ask again.")) is string t
                && t.StartsWith("This step was not performed", StringComparison.Ordinal) && t.Contains("may already have run")
                && ActionService.RecoveryText(new Piloto.Actions.PausedException(
                "Paused · Couldn’t confirm this button. No second click was sent.")) == null
                && ActionService.RecoveryText(new Piloto.Actions.PausedException("Paused · Another action is pending.")) == null
                    && ActionService.RecoveryText(new InvalidOperationException("The target changed")) == null,
                    "a changed target goes back to the model instead of pausing");
                using (var screen = new Bitmap(1440, 608))
            {
                var dragCrop = Piloto.Actions.Review.Capture(screen, new Step("drag", x: 500, y: 500));
                var clickCrop = Piloto.Actions.Review.Capture(screen, new Step("click", x: 500, y: 500));
                Check(dragCrop.Area.Size == new Size(240, 108) && dragCrop.Area == clickCrop.Area,
                    "a drag is compared around its start point, like a click");
            }
                {
                var area = new Rectangle(0, 0, 1280, 672); var size = new Size(398, 284); var target = new Point(755, 338);
                var at = ReviewPanel.Place(area, size, target);
                Check(!Rectangle.Inflate(new Rectangle(at, size), 80, 80).Contains(target)
                    && area.Contains(new Rectangle(at, size)), $"the review panel keeps clear of the target at 1280×672: {at}");
            }
            }
            finally { Piloto.Actions.StepGuard.Confirm = saved; }
        }
        }
        Check(!CloudSpeech.Usable("\u0085\uFEFF\u0085") && CloudSpeech.Usable("gsk_abc"), "the checked Groq key is the sent key");
        Check(new LocalCommands().Match("legenda ...", "auto", extras: true) is { action: "label" }
            && new LocalCommands().Match("legenda please", "auto", extras: true) is { action: "label" }, "legenda literal");
        Check(Throws<System.Text.Json.JsonException>(() => Js.Parse("{\"\\ud800\":1}")) || Js.Parse("{\"\\ud800\":1}") is not null,
            "a lone surrogate name never escapes as another exception");
        return Task.CompletedTask;
    }
    static bool Throws<T>(Action action) where T : Exception { try { action(); return false; } catch (T) { return true; } }
}
/// <summary>
/// Audio pending when the review opens is canceled; the review's audio arrives with it; nothing of a
/// closed review.
/// </summary>
internal static partial class Scenarios
{
    // A clip pending when a review opens is cancelled in flight and never delivered;
    // a clip of the review is delivered with its review, and nothing of a closed review comes through later.
    static async Task VoiceReviewGeneration()
    {
        int review = 0, requests = 0, cancelled = 0;
        var gate = new TaskCompletionSource();
        var heard = new List<(string Text, int Review)>();
        var errors = new List<string>();
        var services = new LocalServices(async (request, ct) =>
        {
            Interlocked.Increment(ref requests);
            try { await gate.Task.WaitAsync(ct); }
            catch (OperationCanceledException) { Interlocked.Increment(ref cancelled); throw; }
            return new HttpResponseMessage { Content =
                new StringContent("{\"text\":\"Piloto, confirmar\"}", System.Text.Encoding.UTF8, "application/json") };
        });
        using var voice = new VoiceInput((t, r) => { lock (heard) heard.Add((t, r)); }, e => { lock (errors) errors.Add(e); }, -1, false,
            "pt-BR", services) { Review = () => Volatile.Read(ref review) };
        byte[] Block(bool loud) => Enumerable.Repeat(loud ? (byte)20 : (byte)0, 640).ToArray();
        void Speak() { for (int i = 0; i < 10; i++) voice.Feed(Block(true)); for (int i = 0; i < 13; i++) voice.Feed(Block(false)); }
        async Task Settle() { for (int i = 0; i < 40 && voice.Busy; i++) await Task.Delay(25); }
        // 1. Speech before the review: its request is in flight when the review opens.
        Speak();
        for (int i = 0; i < 40 && Volatile.Read(ref requests) == 0; i++) await Task.Delay(25);
        Check(requests > 0, "the outside clip is being transcribed");
        Interlocked.Increment(ref review); voice.Advance();
        await Settle();
        Check(cancelled == requests && heard.Count == 0
            && errors.Count == 0,
            $"cancelled in flight, nothing delivered or reported ({requests}/{cancelled}/{heard.Count}/{errors.Count})");
        // 2. Speech during the review is delivered with that review.
        gate.TrySetResult();
        Speak();
        await Settle();
        Check(heard.Count == 1 && heard[0].Review == 1, "the review clip answers its review");
        // 3. A clip of the review still pending when it closes is dropped.
        gate = new TaskCompletionSource();
        Speak();
        for (int i = 0; i < 40 && !voice.Busy; i++) await Task.Delay(25);
        Interlocked.Increment(ref review); voice.Advance();
        gate.TrySetResult();
        await Settle();
        Check(heard.Count == 1 && errors.Count == 0, "nothing of a closed review comes through");
    }
}
/// <summary>
/// An audio block carries the review generation of its first fragment; one that crosses a transition is
/// dropped.
/// </summary>
internal static partial class Scenarios
{
    // A block carries the review generation of its first fragment; one crossed by a
    // transition is dropped, for 16 kHz (640-byte) and 24 kHz (960-byte) blocks, across reviews A then B.
    static Task AudioGenerations()
    {
        foreach (int rate in new[] { 16000, 24000 })
        {
            int generation = 0, size = rate / 25;
            var blocks = new List<int>();
            var audio = new Audio(rate);
            void Push(int bytes) => audio.Push(new byte[bytes], () => generation, (_, g) => blocks.Add(g));
            Push(size / 2); generation = 1; Push(size / 2);        // crosses A opening: dropped
            Push(size);                                          // inside A: generation 1
            Push(size / 3); generation = 2; Push(size - size / 3); // crosses A closing: dropped
            Push(size);                                          // after A: generation 2
            Push(size / 2); generation = 3; Push(size / 2); generation = 4; Push(size); // B opens and closes
            Check(blocks.SequenceEqual([1, 2, 4]), $"{rate}: {string.Join(",", blocks)}");
        }
        return Task.CompletedTask;
    }
}
