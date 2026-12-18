// The connection guide. Selection is staged, never applied from the guide.
using System.Diagnostics;
using Piloto.App;
using Piloto.Bar;
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Ui;
namespace Piloto.Settings;

/// <summary>
/// The connection guide: a dialog that asks what to use (the ChatGPT account, local models or a realtime
/// API), inspects what is available and returns a suggestion. The selection is only staged in the Connection section, never
/// applied by the guide.
/// </summary>
internal static class SetupGuide
{
    // The choices of each route of the guide (the list is filled again when the route changes).
    static readonly string[] SubscriptionChoices = ["ChatGPT via Codex"];
    static string[] LocalChoices() => [Tr("Detect automatically"), "Ollama", "MonstarX Studio"];
    static readonly string[] LiveChoices = ["Gemini Live • Google", "Gemini Live • OpenRouter"];
    /// <summary>Path of the built-in Whisper model (<c>base.bin</c> in <see cref="Infrastructure.Installation.Models"/>: three
    /// folders above the executable in the repository, %LOCALAPPDATA%\SkydiveWindows\models when installed); if it exists, local
    /// voice is installed.</summary>
    internal static string WhisperPath => Path.Combine(Infrastructure.Installation.Models, "base.bin");
    /// <summary>
    /// The guide's suggestion: the provider's index in the list, the model, whether it uses whisper-server, and the note, privacy
    /// and speed texts shown on the card.
    /// </summary>
    internal record Suggestion(int Provider, string Model, bool Server, string Note, string Privacy, string Speed);
    static string Tr(string text, IReadOnlyDictionary<string, string>? values = null) => I18n.Tr(text, values);
    /// <summary>
    /// Reads the ChatGPT account through Codex (app-server) and returns the vision models, or null without sign-in, without Codex
    /// or in an isolated run. Runs in the background; only this read-only discovery is retried once on an I/O error.
    /// </summary>
    internal static async Task<Providers.CodexModel[]?> InspectAccount(CancellationToken ct)
    {
        // Isolated test launches never read the signed-in account.
        if (PilotContext.Isolated) return null;
        try { CodexServer.Command(); } catch (InvalidOperationException) { return null; }
        // Only retry this read-only discovery, never a submitted model turn.
        for (int attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var server = new CodexServer();
                using var stop = ct.Register(() => server.Close());
                if (!await server.Account().ConfigureAwait(false)) return null;
                return Providers.CodexModels((await server.Request("model/list")
                    .ConfigureAwait(false))?["data"] as System.Text.Json.Nodes.JsonArray ?? []);
            }
            catch (IOException) when (attempt == 0 && !ct.IsCancellationRequested)
            {
                await Task.Delay(500, ct).ConfigureAwait(false);
            }
        }
    }
    /// <summary>
    /// Builds the suggestion of a route: provider 0 = ChatGPT, 4/5 = Ollama/Studio (-1 detects), 7/8 = Gemini Live
    /// through Google/OpenRouter. Pure function: it only decides texts and model from what was inspected.
    /// </summary>
    internal static Suggestion Pick(int provider, bool hasKey, bool signedIn, bool supportsSpeech, bool embedded,
        (string Ollama, string Studio, bool Speech) local)
    {
        // Live route: Gemini Live through Google or OpenRouter, the first with a key, else Google.
        if (provider is 7 or 8)
        {
            string model = provider == 7 ? GeminiWire.GoogleModels[0] : GeminiWire.RouterModels[0];
            string name = provider == 7 ? "Gemini Live · Google AI Studio" : "Gemini Live · OpenRouter";
            return new(provider, model, false, hasKey ? Tr("API key found")
                : Tr("Add your {provider} API key on the next screen.", new Dictionary<string, string> { ["provider"] = name }),
                // privacy = tr(descriptions[id]): the microphone streams straight to the Live model.
                Tr(provider == 7
                    ? "While listening, Google receives mic audio and your primary screen at up to 1 frame/sec, even during silence. " +
                    "Free-tier data may be used to improve Google products."
                    : "While listening, OpenRouter and Google receive mic audio and your primary screen at up to 1 frame/sec, even " +
                        "during silence. Uses your OpenRouter key and credits. Realtime is in alpha."),
                Tr(provider == 7 ? "1.31 s to request a label in our changing-screen test."
                    : "1.16 s to request a label in our changing-screen test."));
        }
        if (provider == -1) provider = local.Ollama != "" || local.Studio == "" ? 4 : 5;
        string choice = provider switch { 0 => "", 4 => local.Ollama, 5 => local.Studio,
            _ => throw new ArgumentOutOfRangeException(nameof(provider)) };
        string note = provider switch
        {
            0 => signedIn ? Tr("ChatGPT sign-in confirmed in Codex.") : Tr("Sign in to ChatGPT through Codex and refresh the check."),
            4 when choice == "" => Tr("No verified vision model. In a terminal, run ollama pull qwen3-vl:2b-instruct and refresh."),
            5 when choice == "" => Tr("Load a vision model in Studio and enable the local API."),
            _ => Tr("Local vision model verified.")
        };
        note += " " + (!supportsSpeech ? Tr("The selected language allows only text with Whisper.") : local.Speech
            ? Tr("whisper-server available.") : embedded ? Tr("Built-in Whisper installed.") : Tr("Start whisper-server to use voice."));
        return new(provider, choice, supportsSpeech && local.Speech && !embedded, note,
            provider == 0
                ? Tr("If enabled, Groq receives the audio. With local Whisper, the audio stays on the PC. ChatGPT receives text and " +
                "images from requests sent to the model. Account limits apply.") :
            Tr("Applying this suggestion turns Groq off. Voice and images stay on this PC. Turn off Ollama cloud features."),
            Tr("Built-in commands don’t wait for the vision model. The speed of the rest depends on the model and the computer."));
    }
    /// <summary>The ChatGPT model: gpt-6.1-terra, else the preferred one, else the first; empty without a catalog.</summary>
    internal static string ChatModel(Providers.CodexModel[]? models) =>
        models == null ? "" : (models.FirstOrDefault(m => m.Id == "gpt-6.1-terra") ?? models.FirstOrDefault(m => m.Preferred)
            ?? models.FirstOrDefault())?.Id ?? "";
    /// <summary>
    /// Shows the guide as a modal dialog over owner and returns the accepted suggestion ("Use suggestion"), or null on going back.
    /// Called by the Connection section; the checks run in the background and the result returns to the UI thread.
    /// </summary>
    internal static Suggestion? Show(Form owner, LocalServices services, Func<int, bool> keyAvailable, bool speech)
    {
        using var guide = new GuideDialog(services, keyAvailable, speech);
        // The guide opens on its route choices; nothing is inspected until one is picked.
        return guide.Run(owner);
    }

    // The guide dialog: the controls, the inspection in flight and the accepted suggestion of one Show().
    sealed class GuideDialog : IDisposable
    {
        readonly LocalServices services;
        readonly Func<int, bool> keyAvailable;
        readonly bool speech;
        readonly BarStyle style;
        readonly Tokens t;
        readonly Form dlg;
        readonly Dropdown route, choices;
        readonly Label model, note, privacy, speed;
        readonly PillButton back, docs, refresh, use;
        int ticket;
        CancellationTokenSource? pending;
        Suggestion? result;

        internal GuideDialog(LocalServices services, Func<int, bool> keyAvailable, bool speech)
        {
            this.services = services;
            this.keyAvailable = keyAvailable;
            this.speech = speech;
            // The guide in the Piloto design — a title in Space Grotesk, the two lists as rounded fields, the
            // suggestion in a card and the buttons as pills. Texts, names and the flow are unchanged.
            style = BarStyle.SystemTheme();
            t = style.T;
            dlg = new Form
            {
                Text = Tr("Piloto • Connection guide"),
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false,
                MinimizeBox = false,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                AutoScaleMode = AutoScaleMode.None,
                AutoScroll = true,
                ShowIcon = false,
                BackColor = t.Window,
                ForeColor = t.Text,
            };
            dlg.ClientSize = new(Px(488), Px(486));
            dlg.Font = Fonts.Body(Px(13));
            var title = Line(Tr("What would you like to use?"), 20, 30, Fonts.Title(Px(20)), t.Text, card: false);
            route = new Dropdown { Name = "route", AccessibleName = Tr("What would you like to use?") };
            route.SetBounds(Px(24), Px(62), Px(440), Px(40));
            route.Items.AddRange([Tr("My ChatGPT account"), Tr("Models on this computer"), Tr("Realtime API")]);
            choices = new Dropdown { Name = "choice", AccessibleName = Tr("Option") };
            choices.SetBounds(Px(24), Px(110), Px(440), Px(40));
            model = Line("", 182, 22, Fonts.Body(Px(15), 600), t.AccentText);
            note = Line("", 210, 64, Fonts.Body(Px(13)), t.Soft);
            privacy = Line("", 280, 66, Fonts.Body(Px(12)), t.Tertiary);
            speed = Line("", 352, 36, Fonts.Body(Px(12)), t.Tertiary);
            back = Pill(Tr("Back"), PillKind.Outline); back.DialogResult = DialogResult.Cancel;
            docs = Pill(Tr("Local guide"), PillKind.Ghost);
            refresh = Pill(Tr("Refresh"), PillKind.Ghost);
            use = Pill(Tr("Use suggestion"), PillKind.Accent, "use"); use.Enabled = false;
            PlaceButtons();
            // The suggestion card behind the four lines.
            dlg.Paint += (_, e) => PaintCard(e.Graphics);
            style.Frame(dlg);
            dlg.CancelButton = back; dlg.Controls.AddRange([title, route, choices, model, note, privacy, speed, back, docs, refresh, use]);
            Wire();
        }

        internal Suggestion? Run(Form owner) => dlg.ShowDialog(owner) == DialogResult.OK ? result : null;

        public void Dispose() => dlg.Dispose();

        int Px(float n) => (int)Math.Round(n * dlg.DeviceDpi / 96d);

        Label Line(string value, int top, int height, Font font, Color color, bool card = true)
        {
            var label = new Label { Text = value, UseMnemonic = false, Font = font, ForeColor = color, BackColor = card ? t.Surface
                : t.Window, AutoEllipsis = true };
            label.SetBounds(Px(card ? 40 : 24), Px(top), Px(card ? 408 : 440), Px(height));
            return label;
        }

        PillButton Pill(string text, PillKind kind,
            string name = "") { var b = new PillButton(kind) { Text = text, Name = name, Theme = style }; return b; }

        void PlaceButtons()
        {
            int x = Px(24);
            foreach (var b in new[] { back, docs, refresh })
            {
                int w = b.NaturalWidth();
                b.SetBounds(x, Px(426), w, Px(36));
                x += w + Px(8);
            }
            use.SetBounds(Px(464) - Math.Max(Px(140), use.NaturalWidth()), Px(426), Math.Max(Px(140), use.NaturalWidth()), Px(36));
        }

        void PaintCard(Graphics g)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = BarStyle.Rounded(new RectangleF(Px(24) + .5f, Px(166) + .5f, Px(440) - 1, Px(240) - 1), Px(16));
            using var fill = new SolidBrush(t.Surface);
            using var edge = new Pen(t.Border);
            g.FillPath(fill, path);
            g.DrawPath(edge, path);
        }

        void Wire()
        {
            dlg.FormClosing += (_, _) => { ticket++; pending?.Cancel(); };
            route.SelectedIndexChanged += (_, _) =>
            {
                int path = route.SelectedIndex;
                choices.Items.Clear();
                choices.Items.AddRange(path switch { 0 => SubscriptionChoices, 1 => LocalChoices(), _ => LiveChoices });
                choices.Enabled = path != 0; docs.Visible = refresh.Visible = path != 2;
                // list.value = choice || providers[0]; the suggestion prefers the first Live provider with a key.
                choices.SelectedIndex = path == 2 ? (keyAvailable(7) || !keyAvailable(8) ? 0 : 1) : 0;
            };
            choices.SelectedIndexChanged += async (_, _) => await Inspect();
            refresh.Click += async (_, _) => await Inspect();
            docs.Click += (_, _) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo("https://github.com/Lordymine/piloto/blob/master/docs/local-models.md")
                    {
                        UseShellExecute = true
                    })?.Dispose();
                }
                catch (Exception ex) { note.Text = ex.Message; }
            };
            use.Click += (_, _) => { if (result != null) dlg.DialogResult = DialogResult.OK; };
        }

        async Task Inspect()
        {
            int path = route.SelectedIndex;
            if (choices.SelectedIndex < 0) return;
            int provider = path switch { 0 => 0, 1 => new[] { -1, 4, 5 }[choices.SelectedIndex], _ => 7 + choices.SelectedIndex };
            int current = ++ticket;
            pending?.Cancel();
            using var check = new CancellationTokenSource(); pending = check;
            use.Enabled = false; result = null; model.Text = Tr("Verifying…"); note.Text = privacy.Text = speed.Text = "";
            try
            {
                bool account = false;
                Providers.CodexModel[]? catalog = null;
                (string Ollama, string Studio, bool Speech) local = ("", "", false);
                if (path == 1) local = await services.Suggest(check.Token);
                if (path == 0)
                {
                    var login = InspectAccount(check.Token);
                    var whisper = services.WhisperReady(check.Token);
                    await Task.WhenAll(login, whisper);
                    catalog = await login; account = catalog != null; local.Speech = await whisper;
                }
                if (current != ticket || check.IsCancellationRequested) return;
                Present(Suggest(provider, account, local, catalog), catalog);
            }
            catch (Exception) { if (current == ticket) model.Text = Tr("Check unavailable. Try refreshing."); }
            finally { if (current == ticket) pending = null; }
        }

        Suggestion Suggest(int provider, bool account, (string Ollama, string Studio, bool Speech) local,
            Providers.CodexModel[]? catalog)
        {
            var pick = Pick(provider, provider is 7 or 8 && keyAvailable(provider), account, speech, File.Exists(WhisperPath), local);
            if (pick.Provider == 0) pick = pick with { Model = ChatModel(catalog) };
            if (pick.Provider == 0 && pick.Model == "") pick =
                pick with { Note = Tr("Sign in to ChatGPT on the next screen.") + " " + pick.Note };
            return pick;
        }

        void Present(Suggestion pick, Providers.CodexModel[]? catalog)
        {
            result = pick;
            model.Text = result.Provider == 0 ? catalog == null ? "ChatGPT via Codex"
                : Tr("ChatGPT via Codex • {count} with vision", new Dictionary<string, string>
                    { ["count"] = catalog.Length.ToString(System.Globalization.CultureInfo.CurrentCulture) })
                : result.Model == "" ? Tr("Model required") : result.Model;
            note.Text = result.Note; privacy.Text = result.Privacy; speed.Text = result.Speed; use.Enabled = true;
        }
    }
}


