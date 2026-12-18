# Settings — the settings window and its five sections

Namespace `Piloto.Settings`.

## What it does
The settings window: a side menu with five sections, a scrolling content area and an action bar.
Each section is a `SettingsSection` in its own file that builds its page, hydrates the controls (`Load`), says what "Save connection" writes from it (`Collect`/`Snapshot`) and whether it differs from what was saved.
Connection (and the voice route that depends on it) only takes effect with "Save connection"; Agent, Permissions, General and the live conversation apply each change at once (see "When a change takes effect").
It also includes the connection guide (`SetupGuide`), which suggests a connection without applying it.

## When a change takes effect
| Section | When it takes effect | How |
|---|---|---|
| Connection (provider, key, URL, model, speed, language) and the voice route of the Voice section (transcriber, wake word, listen on launch) | Only with **"Save connection"** | The section declares what it writes in `Collect(JsonObject prefs, SettingsSave save)` and what it compares in `Snapshot()` (`IsDirty`); `SettingsWindow.Save` → `Commit` calls each section's `Collect` (order Connection, Agent, Permissions, Voice) and then `ConnectionService.SaveSettings` |
| Agent, Permissions, General and the live conversation (Voice section) | **At once**, on every change | `CheckBox`: `SettingsSection.Immediate(box, apply, saved)` — writes on `Click` (never during hydration) and, if the write fails, returns to the saved value and shows the warning. Other controls do the same in their own event (`SelectedIndexChanged`, `SelectionChanged`…), returning early if `Loading` or if the window is not visible, and revert with `Loading` on |

- `Loading` (the window's, exposed by the section) stays on while the window adjusts controls itself (hydration in
  `Load`, a reverted value): change events apply nothing. In `Segmented`/`Slider`, use `Display` during hydration.
- The immediate write goes through `BarWindow.ApplyPreference(string name, System.Text.Json.Nodes.JsonNode? value)`
  (`App/BarWindow.cs`): it copies `Context.Config`, sets `next[name] = value`, saves `preferences.json` and only then swaps the
  live config; a failure throws and leaves the config as it was. Some options have their own method that follows the same pattern:
  `BarWindow.ApplyTheme`, `BarWindow.SetAutomaticUpdates`, `ActionService.ApplyPointerMode`,
  `ActionService.ApplyConfirmActions`, `AgentService.ApplyAgentSettings`.
- **New preference:** it is not declared anywhere — the live config (`PilotContext.Config`) is the `JsonObject` of
  `preferences.json`. Pick the name (camelCase), write it with `Pilot.ApplyPreference("name", value)` and read it with
  `PilotContext.True(Config["name"])` or `PilotContext.Str(Config["name"])`, treating its absence as the default. Real
  example (`AgentSection`): `Immediate(slow, on => Pilot.ApplyPreference("slow", on), () => True(Config["slow"]))`.

## Depends on
- `App/BarWindow`, `App/PilotContext` — the bar that owns the window, its services and preference writes (`ApplyPreference`, `ApplyTheme`, `ClearRecent`).
- `Connection/ConnectionService` (`SaveSettings`, `ProviderIds`, `CloudVoiceEligible`), `Connection/Providers`, `Models/CodexServer`, `Models/LocalServices` — saving and discovering connections and models.
- `Voice/VoiceService` — cloud keys and the microphone test.
- `Bar/BarStyle` and `Ui` (`SettingsPage`, `NavItem`, `PillButton`, `Dropdown`, `Fonts`, `TextBlock`) — theme and controls.
- `Infrastructure` (`I18n`, `Languages`, `Permissions`), `Models` (`GeminiWire`), `Compat/Js`, `Actions`, `Desktop`, `Agent` — texts, languages, permissions and agent options.

## Used by
- `App/BarWindow` — `OpenSettings` creates and opens the `SettingsWindow`; `SettingsWindow` receives update progress.
- `Bar/BarStatus` — `SettingsWindow.ProviderNames` for the model line.
- `Connection`, `Voice`, `Ui` — `SettingsWindow` (provider names/order), `SetupGuide.WhisperPath`.
- Tests — `SettingsWindow.AskDiscard` and the control names of the pages.

## Files
| File | What it holds |
|---|---|
| `SettingsWindow.cs` | `SettingsWindow` (partial): provider texts, menu, content, action bar, warnings, section switching. |
| `SettingsWindow.Theme.cs` | `SettingsWindow` (partial): the Piloto theme on the whole window (`Dress`, `ApplyTheme`) and the layout of the visible section and the action bar (`FitPage`, `LayoutActions`). |
| `SettingsWindow.Lifecycle.cs` | `SettingsWindow` (partial): `Open`, "Save connection" (checks + a single save of the sections), `CloseSettings`, `Abandon`. |
| `SettingsSection.cs` | `SettingsSection` (abstract base of each section) and `SettingsSave` (the decisions of a "Save connection"). |
| `ConnectionSection.cs` | `ConnectionSection`: Connection — provider cards/list, key, URL, model, speed, language; answers `CanSpeak`, `CloudAvailable`… |
| `ConnectionSection.Provider.cs` | `ConnectionSection` (partial): `LoadProvider` (sign-in, key, model list, tickets), ChatGPT voice, guide. |
| `AgentSection.cs` | `AgentSection`: Agent — agent mode, limits, control hints, confirmations, slower mouse, personal instructions. |
| `VoiceSection.cs` | `VoiceSection`: Voice — transcriber (Groq/Gemini/Whisper), listen on launch, wake word, microphone, live conversation. |
| `PermissionsSection.cs` | `PermissionsSection`: Permissions — desktop control, capture, microphone, control names (`shareControls`, applies at once) and the "Diagnostic log": an "Open folder" button that opens `DiagnosticLog.Folder` (it is not a switch; the log is always on outside tests). |
| `GeneralSection.cs` | `GeneralSection`: General — shortcut, theme, pointer tolerance, suggestions, version and updates. |
| `SettingsOptions.cs` | `ModelOption`, `LanguageOption`, `SpeedOption`: list items (text shown + saved value). |
| `SetupGuide.cs` | `SetupGuide`: the connection guide, `Suggestion`, the ChatGPT account inspection and `WhisperPath`. |

## Watch out
- Hierarchy: `Ui/SettingsPage` → `SettingsSection` (abstract; derived sections implement `Title` and override `Load`, `Collect`, `Snapshot`, `Dress`, `HiddenControls`) → `ConnectionSection`, `AgentSection`, `VoiceSection`, `PermissionsSection`, `GeneralSection`.
- The menu order is Connection, Agent, Voice, Permissions, General; the `Collect` order on save is Connection, Agent, Permissions, Voice. Permissions is created before Voice because it owns the microphone button that Voice shows.
- `Loading` (the window's) turns change events off while the window adjusts controls; changes that apply at once use `SettingsSection.Immediate` (on `Click`, never during hydration). See "When a change takes effect".
- Closing with an unsaved connection asks first (`AskDiscard` in tests); `Abandon` invalidates pending provider loads.
- The control names (`connectionPage`, `tabAgent`, `save`…) are used by the tests: do not rename them.
- The window stays out of screen capture (set by `BarWindow.OpenSettings`): it never appears in a frame sent to the model.
