# App — Piloto's entry point, the bar window and the service base

Namespace `Piloto.App`.

## What it does
Entry point of `Piloto.exe` (`Program`): single instance, `--stop`, the `--uia`/`--ocr` helper modes and opening the bar.
The bar window (`BarWindow`) only builds the controls, creates the services and wires the window events to them; it has no business rules.
`PilotContext` is the shared state (live config, preferences, status, language, bridge to the UI thread) and `BarModel` is the bar's state as the services see it.
`PilotService` is the abstract base of all services; `PilotServices` is the registry that creates a window's seven services and hands them to each other.

## Depends on
- `Actions/ActionService`, `Agent/AgentService`, `Connection/ConnectionService`, `Conversation/ConversationService`, `Voice/VoiceService`, `Desktop/RecordingService`, `Infrastructure/UpdateService` — the seven services derived from `PilotService`, created by `PilotServices`.
- `Bar/CapsuleBar`, `Bar/BarStyle`, `Bar/Visibility` — the capsule, the theme and the bar's visibility during actions.
- `Settings/SettingsWindow` — opened by `BarWindow.OpenSettings`.
- `Desktop/Win32`, `Desktop/Capture`, `Desktop/UiaWorker`, `Actions/LabelWorker` — native calls, the preview capture and the helper modes.
- `Infrastructure` (`Preferences`, `I18n`, `DiagnosticLog`, `StatusText`), `Connection/Providers` (`WindowsKeyStore`) and `Models/LocalServices` — what `PilotContext` holds.

## Used by
- Every service folder (`Actions`, `Agent`, `Connection`, `Conversation`, `Voice`, `Desktop`, `Infrastructure`) — they inherit from `PilotService` and read `PilotContext`/`BarModel`.
- `Bar` — `CapsuleBar` and its components receive the `BarWindow` (services, `Widgets`, context).
- `Settings` — the sections read and save preferences through the `BarWindow` (`ApplyPreference`, `ApplyTheme`, `Context`).
- `tests/Piloto.Tests` and `tests/Piloto.DesktopTests` — they build the `BarWindow` with `PilotContext.Isolated`.

## Files
| File | What it has |
|---|---|
| `Program.cs` | `Program.Main`: the Velopack hook, `--stop`, `--uia` (MTA thread), `--ocr`, the single-instance mutex and the `BarWindow` message loop. |
| `BarWindow.cs` | `BarWindow` (the bar window; implements `IPilotWindow`): creates the context and services, wires events, global shortcuts, the second-instance pipe, opening Settings. |
| `BarWindow.Visibility.cs` | `BarWindow` (partial): the bar as the visibility controller (`Bar/Visibility`) sees it (`BarVisibility`, `WindowAdapter`) and the click pass-through during UI Automation queries (`BarPassThrough`). |
| `BarControls.cs` | `BarControls`: the full-panel controls and the capsule field whose values are the bar's state. |
| `BarModel.cs` | `BarModel`: the bar's state (request, status, cloud, microphone, level, confirmation) as the services see it, without touching controls. |
| `PilotContext.cs` | `PilotContext`: live config, preferences file, key store, local services, language, status, `Post`/`OnUi`, `Save`. |
| `PilotService.cs` | `PilotService` (abstract base), `PilotServices` (registry of the seven services) and `IPilotWindow` (what the services ask of the window). |
| `TrayMenu.cs` | `TrayMenu`: tray icon and menu, Ctrl/Alt+Space, "Confirm actions", pointer tolerance, app icons. |
| `SingleInstance.cs` | `SingleInstance`: per-user/session pipe name and `Signal("show"/"stop")` from a second launch. |
| `EscapeHook.cs` | `EscapeHook`: Esc as a global key during a request (created and controlled by `ActionService`). |

## App startup
1. `Program.Main` (`Program.cs`): first `VelopackApp.Build().SetAutoApplyOnStartup(false).Run()` (handles the
   Setup, updates and uninstall, then exits; without those arguments it returns at once, also when running from `bin/`). Then `--stop` wins over the other flags; `--uia` runs the UI Automation helper
   (`Desktop/UiaWorker`) and `--ocr` the OCR helper (`Actions/LabelWorker`), and they exit.
2. Single instance: the `Local\SkydiveWindows.Pilot` mutex. If a bar already exists (or with `--stop`),
   `SingleInstance.Signal("show")` / `("stop")` notifies the running bar through the pipe, and the process exits.
3. `new BarWindow()` (`BarWindow.cs`): `PilotContext`, `PilotServices` (the seven services, in the order Updates, Recording,
   Connection, Voice, Agent, Conversation, Actions), the panel controls, `Voice.Start`, the `CapsuleBar`
   (`Bar/CapsuleBar.cs`), `Connection.Load` (the saved connection) and the 40 ms timer.
4. `SetupTray` (`TrayMenu`: tray, Ctrl/Alt + Space), `ListenForInstances` (the pipe from step 2) and
   `Application.Run`. On the first launch the bar opens Settings (welcome); after that, it shows the bar with
   focus in the field.

## Things to watch
- There is no `Pilot` class anymore: the window is `BarWindow`, and the services **do not live here** — each one is in its own folder and only the base (`PilotService`) and the registry (`PilotServices`) stay in App.
- The base gathers: the context, shortcuts for config/status/bar, the siblings (`Updates`, `Recording`, `Connection`, `Voice`, `Agent`, `Conversation`, `Actions`), `Post`/`OnUi`, log, `Tr`, and the lifecycle `Start` (once) → `Stop` (n times) → `Dispose`. Derived classes override `OnStart`, `OnStop`, `Dispose(bool)`; they never read each other's fields.
- Creation order in `PilotServices`: Updates, Recording, Connection, Voice, Agent, Conversation, Actions; the window disposes the services last (`OnFormClosed`).
- New service: the derived class in the area's folder; in `PilotServices`, the property, the `new` in the constructor (after the siblings it uses when created) and the `Dispose`; the protected sibling property in `PilotService` so the others can see it; the tick, if needed, with `timer.Tick +=` in `BarWindow.WirePanel`/`WireCapsule` (the 40 ms timer calls voice, capsule, agent, conversation and actions, in that wiring order). Step by step in `docs/architecture.md`, "How to…".
- Everything runs on the UI thread; background code comes back through `PilotContext.Post`/`OnUi`. `Post` throws without a handle; `OnUi` is safe.
- Every preference save follows the pattern "copy the live config → change → save → only then swap `Config`" (`PilotContext.Save`, `BarWindow.ApplyPreference`).
- The live config `PilotContext.Config` is a `System.Text.Json.Nodes.JsonObject` (the whole `preferences.json`, with no typed class). Read with `PilotContext.True(node)` / `PilotContext.Str(node)`; save one key with `BarWindow.ApplyPreference(string name, System.Text.Json.Nodes.JsonNode? value)` or several with `PilotContext.Save(Action<JsonObject> change)`. A new key does not need to be declared: missing means the default.
- `PilotContext.Status` is the bar's status line: the setter passes every text through `StatusText.Localize` (`Infrastructure/StatusText.cs`) before writing to the `BarModel`; whoever reads the text elsewhere (model, log) gets the original English.
- The lowercase `BarWindow` properties (`input`, `ask`, `status`…) are shortcuts inherited from `Pilot`, used by tests and by the tray.
- `PilotContext.Isolated` (turned on by the tests) prevents reading/saving real preferences, keys, logs and services.
