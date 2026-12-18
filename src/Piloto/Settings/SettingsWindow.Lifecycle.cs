// Opening the settings, "Save connection" and closing. The steps that belong to one section are that section's (Load,
// Collect, Snapshot); this file only runs them in order.
using System.Text.Json.Nodes;
using Piloto.Voice;
using static Piloto.App.PilotContext;
namespace Piloto.Settings;

internal sealed partial class SettingsWindow
{
    /// <summary>Opens the settings: each section loads its controls, Connection is shown and its provider loaded; what is
    /// then on screen is the saved connection.</summary>
    /// <param name="reconnect">Detect a usable connection again (the first run, or a ChatGPT session that failed).</param>
    internal async Task Open(bool reconnect = false)
    {
        Loading = true;
        First = !True(Pilot.Context.Config["onboarded"]);
        foreach (var section in Sections) section.Load();
        Loading = false;
        Tabs("Connection");
        await Connection.LoadProvider(false, First || reconnect);
        // The connection as loaded is the saved one; any later difference is "Connection not saved".
        foreach (var section in Sections) section.MarkSaved();
        hydrated = true;
        SetDirty(false);
        watch.Start();
    }

    /// <summary>ui("updateProgress", text): the check button waits and the status shows the progress.</summary>
    internal void UpdateProgress(string text)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(() => UpdateProgress(text)); return; }
        General.UpdateProgress(text);
    }

    /// <summary>Invalidates every pending load (closing with X or Alt+F4, like closeSettings()).</summary>
    internal void Abandon() => Connection.Abandon();

    /// <summary>Closes the settings and shows the bar again; an unsaved connection is only discarded after asking.</summary>
    internal void CloseSettings()
    {
        if (closing) return;
        if (hydrated) SetDirty(Dirty());
        if (dirty && !ConfirmDiscard()) return;
        closing = true;
        Agent.FlushInstructions();
        Connection.Discard();
        Close();
        Pilot.Reveal();
    }

    // "Save connection" (the first run: Continue, then Start listening): the connection's checks, the cloud key, the
    // access check when listening starts, then one save of every section's part.
    async Task Save(bool listen)
    {
        if (Permissions.Checking || !save.Enabled) return;
        var plan = new SettingsSave();
        if (!Connection.ReadyToSave(plan)) return;
        if (First && page != "Permissions") { Tabs("Permissions"); return; }
        // Consent and key come first, so listening is decided on the route that will really run.
        Voice.PrepareCloud(plan);
        plan.Start = listen && Connection.CanSpeak && Connection.KeepsKey;
        if (plan.Start)
        {
            await Permissions.CheckAccess(["input", "screen", "mic"]);
            if (!Visible || Warned) return;
        }
        try
        {
            save.Enabled = false;
            Commit(plan);
        }
        catch (Exception e)
        {
            Tabs("Connection");
            Warning(Tr(e.Message));
        }
        finally { Buttons(); }
    }

    // One write of the sections' parts (Connection, Agent, Permissions, Voice: the order of the saved settings), then the
    // transcriber and listening take effect and the window closes.
    void Commit(SettingsSave plan)
    {
        var prefs = new JsonObject();
        foreach (var section in new SettingsSection[] { Connection, Agent, Permissions, Voice }) section.Collect(prefs, plan);
        // An environment key is used, never saved.
        if (plan.GroqKey != null && VoiceService.GroqEnvironmentKey == null) prefs["groqKey"] = plan.GroqKey;
        if (plan.GeminiKey != null && VoiceService.GeminiEnvironmentKey == null) prefs["geminiKey"] = plan.GeminiKey;
        Pilot.Services.Connection.SaveSettings(prefs);
        foreach (var section in Sections) section.MarkSaved();
        SetDirty(false);
        if (plan.GroqKey != null) CloudSpeech.Key = plan.GroqKey;
        // The cloud transcriber takes effect with the saved settings (its key dialog may still decline it).
        Pilot.Services.Voice.SetCloud(plan.WantCloud, plan.CloudProvider);
        CloseSettings();
        if (plan.Start) Pilot.Services.Voice.Listen();
        else if (plan.Provider == "chatgpt") Pilot.Services.Connection.Warm();
    }
}
