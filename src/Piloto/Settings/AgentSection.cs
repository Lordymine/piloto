// The agent's options: the Agent section of the settings window.
using System.Text.Json.Nodes;
using System.Diagnostics;
using Piloto.Agent;
using Piloto.Bar;
using Piloto.Infrastructure;
using Piloto.Models;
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
    readonly CheckBox confirmActions = new ToggleSwitch { Name = "confirmActions" }, slow = new ToggleSwitch { Name = "slow" },
        persistentThread = new ToggleSwitch { Name = "persistentThread" };
    // How much the model may think before answering (low, medium, high), applied at once.
    readonly Dropdown effort = new() { Name = "reasoningEffort" };
    readonly Slider stepsSlider = new() { Name = "agentStepsSlider", AccessibleName = Tr("Steps per goal") },
        minutesSlider = new() { Name = "agentMinutesSlider", AccessibleName = Tr("Maximum time") };
    readonly Label agentNote = Note("agentNote");
    // What Piloto remembers between sessions (memory.json), with adding and forgetting.
    readonly TextBox memoryList = new() { Name = "memoryList", Multiline = true, ReadOnly = true, Height = 96,
        ScrollBars = ScrollBars.Vertical, WordWrap = true };
    readonly TextBox memoryFact = new() { Name = "memoryFact", MaxLength = Memory.MaxLength, AccessibleName = Tr("New memory"),
        PlaceholderText = Tr("E.g.: I prefer short answers") };
    readonly PillButton memoryAdd = new(PillKind.Outline) { Name = "memoryAdd", Text = Tr("Remember") },
        memoryClear = new(PillKind.Outline) { Name = "memoryClear", Text = Tr("Forget all") },
        skillsFolder = new(PillKind.Outline) { Name = "skillsFolder", Text = Tr("Skills folder") };
    readonly System.Windows.Forms.Timer typing = new() { Interval = 600 };
    // The recap of the last exchanges kept between sessions (conversation.json), with a way to forget it.
    readonly TextBox conversationList = new() { Name = "conversationList", Multiline = true, ReadOnly = true, Height = 80,
        ScrollBars = ScrollBars.Vertical, WordWrap = true };
    readonly PillButton conversationClear = new(PillKind.Outline) { Name = "conversationClear", Text = Tr("Forget conversation") };
    // The MCP servers configured in mcp.json, with a button that opens the file for editing.
    readonly TextBox mcpList = new() { Name = "mcpList", Multiline = true, ReadOnly = true, Height = 64,
        ScrollBars = ScrollBars.Vertical, WordWrap = true };
    readonly PillButton mcpEdit = new(PillKind.Outline) { Name = "mcpEdit", Text = Tr("Edit mcp.json") };
    // The ChatGPT threads left behind, to resume one or start a new one.
    readonly Dropdown threads = new() { Name = "threads" };
    readonly PillButton threadResume = new(PillKind.Outline) { Name = "threadResume", Text = Tr("Resume") },
        threadNew = new(PillKind.Outline) { Name = "threadNew", Text = Tr("New thread") };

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
        persistentThread.Text = Tr("Keep the ChatGPT thread between requests");
        // Turning it off forgets the kept thread, so turning it on again never resumes a stale one.
        Immediate(persistentThread, on =>
        {
            Pilot.ApplyPreference("persistentThread", on);
            if (!on) Pilot.Services.Connection.ClearThread();
        }, () => True(Config["persistentThread"]));
        effort.Items.AddRange([Tr("Low"), Tr("Medium"), Tr("High")]);
        effort.SelectedIndexChanged += (_, _) =>
        {
            if (!Window.Visible || Loading) return;
            try { Pilot.ApplyPreference("reasoningEffort", EffortValue(effort.SelectedIndex)); }
            catch (Exception e)
            {
                Loading = true;
                try { effort.SelectedIndex = EffortIndex(Str(Config["reasoningEffort"])); } finally { Loading = false; }
                Warning(Tr(e.Message));
            }
        };
        preferences.TextChanged += (_, _) => { if (Window.Visible && !Loading) { typing.Stop(); typing.Start(); } };
        typing.Tick += (_, _) => { typing.Stop(); ApplyInstructions(); };
        memoryAdd.Click += (_, _) => AddMemory();
        memoryClear.Click += (_, _) => { Memory.Shared.Clear(); RefreshMemory(); };
        skillsFolder.Click += (_, _) => OpenSkills();
        conversationClear.Click += (_, _) => { ConversationLog.Shared.Clear(); RefreshConversation(); };
        mcpEdit.Click += (_, _) => EditMcp();
        threads.SelectedIndexChanged += (_, _) => threadResume.Enabled = threads.SelectedIndex >= 0;
        threadResume.Click += (_, _) =>
        {
            if (threads.SelectedIndex < 0) return;
            Pilot.Services.Connection.ResumeThread(threads.SelectedIndex);
            RefreshThreads();
        };
        threadNew.Click += (_, _) => { Pilot.Services.Connection.NewThread(); RefreshThreads(); };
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
        var memoryRow = new SettingsRow(Tr("Memory")) { Name = "memoryRow", Stacked = true, Flat = true };
        memoryRow.AddBelow(memoryList);
        var memoryEntry = new SettingsRow("") { Name = "memoryEntryRow" };
        memoryEntry.AddBelow(memoryFact, memoryAdd, memoryClear, skillsFolder);
        var mcpRow = new SettingsRow(Tr("MCP servers")) { Name = "mcpRow", Stacked = true, Flat = true };
        mcpRow.AddBelow(mcpList);
        var mcpEntry = new SettingsRow("") { Name = "mcpEntryRow" };
        mcpEntry.AddBelow(mcpEdit);
        var threadRow = new SettingsRow(Tr("Earlier threads")) { Name = "threadRow", Stacked = true, Flat = true };
        threadRow.AddBelow(threads);
        var threadEntry = new SettingsRow("") { Name = "threadEntryRow" };
        threadEntry.AddBelow(threadResume, threadNew);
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
                new SettingsRow(Tr("Reasoning effort"), effort).Hint(Note()
                    .With(Tr("How long the model may think before answering; higher is slower and more careful"))),
                new SettingsRow(Tr("ChatGPT thread"), persistentThread).Hint(Note()
                    .With(Tr("Resumes the same thread after a restart, keeping the conversation; a new conversation starts another"))),
                limits) { Name = "agentCard" },
            agentNote, instructions,
            new SectionHeader(Tr("Memory"), Tr("What Piloto remembers between sessions. Update it with \"lembre que …\" or here.")),
            new SettingsCard(memoryRow, memoryEntry) { Name = "memoryCard" },
            new SectionHeader(Tr("MCP servers"), Tr("Extra tools from Model Context Protocol servers you configure in mcp.json.")),
            new SettingsCard(mcpRow, mcpEntry) { Name = "mcpCard" },
            new SectionHeader(Tr("ChatGPT threads"), Tr("ChatGPT conversations kept on this computer. Resuming one continues from where it stopped; a new thread starts empty.")),
            new SettingsCard(threadRow, threadEntry) { Name = "threadCard" },
            new SectionHeader(Tr("Earlier sessions"), Tr("The last exchanges, kept only on this computer to give the next session context.")),
            new SettingsCard(new SettingsRow(Tr("Conversation")) { Name = "conversationRow", Stacked = true, Flat = true }
                .AddBelow(conversationList), new SettingsRow("") { Name = "conversationActions" }
                .AddBelow(conversationClear)) { Name = "conversationCard" });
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

    // The kept exchanges, newest last, one short block each.
    void RefreshConversation()
    {
        var entries = ConversationLog.Shared.Entries();
        conversationList.Text = entries.Length == 0 ? Tr("Nothing kept yet.")
            : string.Join(Environment.NewLine, entries.Select(e => "· " + e.Request + " → " + e.Answer));
        conversationClear.Enabled = entries.Length > 0;
    }

    // The threads left behind (newest first) in the list; resuming needs one, a new thread needs a current one.
    void RefreshThreads()
    {
        var connection = Pilot.Services.Connection;
        threads.Items.Clear();
        foreach (var (_, label, _) in ThreadHistory.Entries(connection.Threads())) threads.Items.Add(label);
        if (threads.Items.Count > 0) threads.SelectedIndex = 0;
        threadResume.Enabled = threads.Items.Count > 0;
        threadNew.Enabled = connection.CurrentThread() != null;
    }

    // The three effort levels, in the order of the list.
    static string EffortValue(int index) => index switch { 1 => "medium", 2 => "high", _ => "low" };
    static int EffortIndex(string? value) => value switch { "medium" => 1, "high" => 2, _ => 0 };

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
        persistentThread.Checked = True(Config["persistentThread"]);
        effort.SelectedIndex = EffortIndex(Str(Config["reasoningEffort"]));
        RefreshConversation();
        RefreshMemory();
        RefreshMcp();
        RefreshThreads();
    }

    // The remembered facts, and the one just typed.
    void RefreshMemory()
    {
        var entries = Memory.Shared.Entries();
        memoryList.Text = entries.Length == 0 ? Tr("Nothing remembered yet.")
            : string.Join(Environment.NewLine, entries.Select(s => "· " + s));
        memoryClear.Enabled = entries.Length > 0;
    }
    // The configured MCP servers (nothing is started); a bad file shows its error.
    void RefreshMcp()
    {
        try
        {
            var servers = new McpServers(McpServers.File);
            var list = servers.Configured();
            mcpList.Text = list.Length == 0 ? Tr("None configured.") : string.Join(Environment.NewLine,
                list.Select(s => "· " + s.Name + ": " + (s.Url
                    ?? s.Command + (s.Args.Length > 0 ? " " + string.Join(' ', s.Args) : ""))));
        }
        catch (Exception e) { mcpList.Text = e.Message; }
    }
    // Opens mcp.json (a valid empty template the first time) in the app Windows associates with it.
    static void EditMcp()
    {
        var folder = System.IO.Path.GetDirectoryName(McpServers.File)!;
        Directory.CreateDirectory(folder);
        if (!File.Exists(McpServers.File)) File.WriteAllText(McpServers.File, "{\n  \"servers\": []\n}\n");
        Process.Start(new ProcessStartInfo(McpServers.File) { UseShellExecute = true });
    }

    // Skills are .md files read on every request; the button only opens the folder.
    static void OpenSkills()
    {
        Directory.CreateDirectory(Skills.Shared.Path);
        Process.Start(new ProcessStartInfo(Skills.Shared.Path) { UseShellExecute = true });
    }
    void AddMemory()
    {
        if (!Memory.Shared.Remember(memoryFact.Text)) return;
        memoryFact.Text = "";
        RefreshMemory();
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
        theme.Scrollbars(memoryList);
        memoryList.Font = memoryFact.Font = Fonts.Body(Px(13));
        theme.Scrollbars(mcpList);
        mcpList.Font = Fonts.Body(Px(13));
        theme.Scrollbars(conversationList);
        conversationList.Font = Fonts.Body(Px(12));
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
