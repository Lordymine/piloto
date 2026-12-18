// The agent's options: the Agent section of the settings window.
using System.Text.Json.Nodes;
using Piloto.Agent;
using Piloto.Bar;
using Piloto.Ui;
using static Piloto.App.PilotContext;
namespace Piloto.Settings;

/// <summary>
/// Agent: agent mode and its limits (steps, minutes), the control hints, the confirmations, the slower mouse and the
/// personal instructions. Everything applies at once; the instructions apply when typing pauses and on close.
/// </summary>
internal sealed class AgentSection : SettingsSection
{
    // Agent mode and its limits, applied at once like the pointer tolerance.
    readonly CheckBox agentMode = new ToggleSwitch { Name = "agentMode" };
    // The agent's control hints (on by default).
    readonly CheckBox agentControls = new ToggleSwitch { Name = "agentControls" };
    readonly NumericUpDown agentSteps =
        new() { Name = "agentSteps", Minimum = AgentGoal.MinSteps, Maximum = AgentGoal.MaxStepsLimit, Value = AgentGoal.DefaultSteps };
    readonly NumericUpDown agentMinutes =
        new() { Name = "agentMinutes", Minimum = AgentGoal.MinMinutes, Maximum = AgentGoal.MaxMinutes, Value = AgentGoal.DefaultMinutes };
    readonly TextBox preferences = new() { Name = "preferences", Multiline = true, AcceptsReturn = true, Height = 96, MaxLength = 3000,
        WordWrap = true };
    readonly CheckBox confirmActions = new ToggleSwitch { Name = "confirmActions" }, slow = new ToggleSwitch { Name = "slow" };
    readonly Slider stepsSlider = new() { Name = "agentStepsSlider", AccessibleName = Tr("Steps per goal") },
        minutesSlider = new() { Name = "agentMinutesSlider", AccessibleName = Tr("Maximum time") };
    readonly Label agentNote = Note("agentNote");
    readonly System.Windows.Forms.Timer typing = new() { Interval = 600 };

    /// <summary>Builds the Agent page.</summary>
    internal AgentSection(SettingsWindow window) : base(window, "Agent", "agentPage")
    {
        BuildPage();
        agentMode.Text = Tr("Agent mode · plan and keep going until the goal is done");
        agentControls.Text = Tr("Agent reads the controls of the active window (names and positions)");
        agentMode.CheckedChanged += (_, _) => AgentChanged();
        agentSteps.ValueChanged += (_, _) => AgentChanged();
        agentMinutes.ValueChanged += (_, _) => AgentChanged();
        agentControls.CheckedChanged += (_, _) => AgentChanged();
        slow.Text = Tr("Slower mouse movement");
        preferences.PlaceholderText = Tr("E.g.: I prefer Chrome; keep answers short; never save files without asking.");
        confirmActions.Text = Tr("Confirm actions");
        Immediate(confirmActions, on => Pilot.Services.Actions.ApplyConfirmActions(on), () => Piloto.Actions.StepGuard.Confirm);
        Immediate(slow, on => Pilot.ApplyPreference("slow", on), () => True(Config["slow"]));
        preferences.TextChanged += (_, _) => { if (Window.Visible && !Loading) { typing.Stop(); typing.Start(); } };
        typing.Tick += (_, _) => { typing.Stop(); ApplyInstructions(); };
    }

    /// <inheritdoc/>
    internal override string Title => Tr("Agent");

    /// <inheritdoc/>
    internal override string Hint => Tr("Planning and limits");

    /// <inheritdoc/>
    internal override IEnumerable<Control> HiddenControls => [agentSteps, agentMinutes];

    // The page: the agent card (mode, controls, confirmations, slower mouse, the two limits), the note and the
    // personal instructions; the sliders stay in sync with the hidden number boxes.
    void BuildPage()
    {
        var stepsBlock = new LabeledSlider(Tr("Steps per goal"), stepsSlider,
            v => v.ToString(System.Globalization.CultureInfo.CurrentCulture)) { Name = "stepsBlock" };
        var minutesBlock = new LabeledSlider(Tr("Maximum time"), minutesSlider, v => v + " min") { Name = "minutesBlock" };
        var limits = new SettingsRow("") { Name = "limitsRow" };
        limits.AddBelow(stepsBlock, minutesBlock);
        var instructions = new SettingsRow(Tr("Personal instructions")) { Name = "instructionsRow", Stacked = true, Flat = true };
        instructions.AddBelow(preferences);
        Add(new SectionHeader(Tr("Agent"), Tr("How Piloto plans and keeps going on its own until it finishes what you asked.")),
            new SettingsCard(
                new SettingsRow(Tr("Agent mode"), agentMode).Hint(Note()
                    .With(Tr("Plans the steps and keeps going on its own until the request is done"))),
                new SettingsRow(Tr("Read the controls of the active window"),
                    agentControls).Hint(Note().With(Tr("Button names and positions help Piloto hit the right target"))),
                new SettingsRow(Tr("Confirm actions"), confirmActions).Hint(Note()
                    .With(Tr("Clicks, typing and keys ask for your confirmation first"))),
                new SettingsRow(Tr("Slower mouse"), slow).Hint(Note()
                    .With(Tr("Visible movements, good for following along or recording"))),
                limits) { Name = "agentCard" },
            agentNote, instructions);
        agentNote.Text =
            Tr(
            "Piloto asks only when information is missing or before sending, buying or deleting. Stop, Esc or moving the mouse ends the " +
            "goal.");
        stepsSlider.Range(AgentGoal.MinSteps, AgentGoal.MaxStepsLimit, 1, 5);
        minutesSlider.Range(AgentGoal.MinMinutes, AgentGoal.MaxMinutes, 1, 2);
        stepsSlider.ValueChanged += () =>
        {
            stepsBlock.Refresh();
            if (agentSteps.Value != stepsSlider.Value) agentSteps.Value = stepsSlider.Value;
        };
        minutesSlider.ValueChanged += () =>
            { minutesBlock.Refresh(); if (agentMinutes.Value != minutesSlider.Value) agentMinutes.Value = minutesSlider.Value; };
        agentSteps.ValueChanged += (_, _) => stepsSlider.Display((int)agentSteps.Value);
        agentMinutes.ValueChanged += (_, _) => minutesSlider.Display((int)agentMinutes.Value);
    }

    void AgentChanged()
    {
        agentSteps.Enabled = agentMinutes.Enabled = agentControls.Enabled = stepsSlider.Enabled = minutesSlider.Enabled = agentMode.Checked;
        if (!Window.Visible || Loading) return;
        try
        {
            Pilot.Services.Agent.ApplyAgentSettings(agentMode.Checked, (int)agentSteps.Value, (int)agentMinutes.Value,
                agentControls.Checked);
        }
        catch (Exception e) { Warning(Tr(e.Message)); }
    }

    /// <inheritdoc/>
    internal override void Load()
    {
        var agent = Pilot.Services.Agent;
        agentMode.Checked = agent.AgentMode; agentSteps.Value = agent.AgentSteps; agentMinutes.Value = agent.AgentMinutes;
        agentControls.Checked = agent.AgentControls;
        agentSteps.Enabled = agentMinutes.Enabled = agentControls.Enabled = stepsSlider.Enabled = minutesSlider.Enabled = agentMode.Checked;
        stepsSlider.Display((int)agentSteps.Value); minutesSlider.Display((int)agentMinutes.Value);
        confirmActions.Checked = Piloto.Actions.StepGuard.Confirm;
        preferences.Text = Str(Config["preferences"]) ?? "";
        slow.Checked = True(Config["slow"]);
    }

    /// <inheritdoc/>
    internal override void Collect(JsonObject prefs, SettingsSave save)
    {
        prefs["preferences"] = preferences.Text;
        prefs["slow"] = slow.Checked;
    }

    /// <inheritdoc/>
    internal override void Dress(BarStyle theme)
    {
        theme.Scrollbars(preferences);
        DressNote(agentNote, theme);
        preferences.Font = Fonts.Body(Px(14));
    }

    // The instructions apply when typing pauses (and on close): the next request connects with them.
    void ApplyInstructions()
    {
        typing.Stop();
        var text = preferences.Text.Length > 3000 ? preferences.Text[..3000] : preferences.Text;
        if ((Str(Config["preferences"]) ?? "") == text) return;
        try { Pilot.ApplyPreference("preferences", text); Pilot.InstructionsChanged(); }
        catch (Exception e) { Warning(Tr(e.Message)); }
    }

    /// <summary>Applies the instructions still waiting for the typing pause (called when the window closes).</summary>
    internal void FlushInstructions() { if (typing.Enabled) ApplyInstructions(); }

    /// <summary>The window closed: the typing timer goes with it.</summary>
    internal void Close() => typing.Dispose();
}
