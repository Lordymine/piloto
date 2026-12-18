// The base of the five sections of the settings window (Connection, Agent, Voice, Permissions, General). Each one builds
// its own page, owns its controls and knows how to load them, what "Save connection" writes from it and whether it differs
// from what was loaded.
using System.Text.Json.Nodes;
using Piloto.App;
using Piloto.Bar;
using Piloto.Ui;
namespace Piloto.Settings;

/// <summary>
/// A section of the settings window: its page (the section is the page, a <see cref="SettingsPage"/>, so that the
/// control names the tests use stay the same), its item in the side menu and its part in the window's
/// lifecycle.
/// </summary>
/// <remarks>
/// A derived section builds the page in its constructor and implements <see cref="Title"/>. It overrides what applies:
/// <see cref="Load"/> (hydrate the controls when the window opens, without applying anything), <see cref="Collect"/> and
/// <see cref="Snapshot"/> (the sections saved with "Save connection"; the others apply each change at once),
/// <see cref="Dress"/> (fonts and colors the generic theme does not cover) and <see cref="HiddenControls"/> (the hidden
/// controls that hold their values). Sections reach each other through <see cref="Window"/>.
/// </remarks>
internal abstract class SettingsSection : SettingsPage
{
    string baseline = "";

    /// <summary>Creates the section and its menu item.</summary>
    /// <param name="window">The settings window the section belongs to.</param>
    /// <param name="id">The section id ("Connection", "Agent", "Voice", "Permissions", "Options").</param>
    /// <param name="pageName">The control name of the page ("connectionPage"…).</param>
    protected SettingsSection(SettingsWindow window, string id, string pageName) : base(pageName)
    {
        Window = window;
        Id = id;
        Tab = new NavItem { Name = "tab" + id };
    }

    /// <summary>The settings window.</summary>
    internal SettingsWindow Window { get; }

    /// <summary>The bar the settings belong to (its services and preferences).</summary>
    protected BarWindow Pilot => Window.Pilot;

    /// <summary>The live preferences.</summary>
    protected JsonObject Config => Pilot.Context.Config;

    /// <summary>The section id, as <see cref="SettingsWindow.Tabs"/> receives it.</summary>
    internal string Id { get; }

    /// <summary>The section's item in the side menu ("tab" + <see cref="Id"/>).</summary>
    internal NavItem Tab { get; }

    /// <summary>The section's name in the side menu; every derived section implements it.</summary>
    internal abstract string Title { get; }

    /// <summary>The line under the name in the side menu (default: empty).</summary>
    internal virtual string Hint => "";

    /// <summary>True while the window adjusts controls itself (hydration, a reverted value): change events
    /// apply nothing.</summary>
    protected bool Loading { get => Window.Loading; set => Window.Loading = value; }

    /// <summary>The hidden controls that hold the section's values (kept in the window's hidden panel).</summary>
    internal virtual IEnumerable<Control> HiddenControls => [];

    /// <summary>Hydrates the controls from the preferences and the services (the window is loading).</summary>
    internal virtual void Load() { }

    /// <summary>The section's part of the connection being edited, compared with what was loaded; empty for a section whose
    /// changes apply at once.</summary>
    internal virtual string Snapshot() => "";

    /// <summary>What "Save connection" writes from this section.</summary>
    /// <param name="prefs">The settings being saved (ConnectionService.SaveSettings), filled in section order.</param>
    /// <param name="save">The decisions of this save (listening, the cloud transcriber).</param>
    internal virtual void Collect(JsonObject prefs, SettingsSave save) { }

    /// <summary>Sets the fonts and colors of the section's own notes (the window applies the theme to every control afterwards).</summary>
    internal virtual void Dress(BarStyle theme) { }

    /// <summary>Takes the current <see cref="Snapshot"/> as the saved state.</summary>
    internal void MarkSaved() => baseline = Snapshot();

    /// <summary>True when the section's part of the connection differs from the saved one.</summary>
    internal bool IsDirty => Snapshot() != baseline;

    /// <summary>A length in 96-dpi units converted to the window's DPI.</summary>
    protected int Px(float n) => Window.Px(n);

    /// <summary>The text in the user's language.</summary>
    protected static string Tr(string text, IReadOnlyDictionary<string, string>? values = null) =>
        Piloto.Infrastructure.I18n.Tr(text, values);

    /// <summary>A note (a wrapping label), with an optional control name.</summary>
    protected static Label Note(string name = "") => new TextBlock { Name = name };

    /// <summary>Shows a warning in the action bar (empty text hides it).</summary>
    protected void Warning(string text = "") => Window.Warning(text);

    /// <summary>A note on the window background: small text in the tertiary color.</summary>
    protected void DressNote(Label note, BarStyle theme)
    {
        note.Font = Fonts.Body(Px(12)); note.ForeColor = theme.T.Tertiary; note.BackColor = theme.T.Window;
    }

    /// <summary>
    /// A switch that applies at once — written when the user toggles it (Click, so that hydration and provider loads
    /// never apply) and returned to the saved value, with a warning, when the write fails.
    /// </summary>
    protected void Immediate(CheckBox box, Action<bool> apply, Func<bool> saved)
    {
        box.Click += (_, _) =>
        {
            if (!Window.Visible || Loading) return;
            try { apply(box.Checked); }
            catch (Exception e) { Loading = true; try { box.Checked = saved(); } finally { Loading = false; } Warning(Tr(e.Message)); }
        };
    }
}

/// <summary>The decisions of a "Save connection": whether listening starts and the chosen cloud transcriber.</summary>
internal sealed class SettingsSave
{
    /// <summary>The connection being saved (the provider selected when "Save connection" was pressed).</summary>
    internal string Provider { get; set; } = "";

    /// <summary>The connection uses an API key (the key field is part of the save).</summary>
    internal bool KeyField { get; set; }

    /// <summary>Listening starts after saving (first run, "Start listening").</summary>
    internal bool Start { get; set; }

    /// <summary>The cloud transcriber stays on for the saved connection.</summary>
    internal bool WantCloud { get; set; }

    /// <summary>The chosen cloud transcriber ("groq" or "gemini").</summary>
    internal string CloudProvider { get; set; } = "groq";

    /// <summary>A Groq key typed in this save's dialog.</summary>
    internal string? GroqKey { get; set; }

    /// <summary>A Google Gemini key typed in this save's dialog.</summary>
    internal string? GeminiKey { get; set; }
}
