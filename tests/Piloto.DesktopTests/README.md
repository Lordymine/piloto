# Piloto.DesktopTests

A separate executable (`WinExe`, .NET 10, WinForms + WPF) with the test and diagnostic modes that **touch the screen, the
mouse, the keyboard, Paint or real connections**. **It does not run in CI**: each
mode is started by hand, with the machine free. The automated tests (xUnit) live in `tests/Piloto.Tests`, which
this project also compiles (`Compile Include="..\Piloto.Tests\**\*.cs"`, except the `Xunit/` folder) to use the test doubles
(`Scenarios.MockCodex`, fake sockets, `CloudSpeechFakes`, `TestEnvironment`).

## Build and run

```powershell
dotnet build tests/Piloto.DesktopTests/Piloto.DesktopTests.csproj
bin/DesktopTests/net10.0-windows/Piloto.DesktopTests.exe --<mode> [values] | Out-Host
$LASTEXITCODE
```

- The output goes to `<root>/bin/DesktopTests/net10.0-windows/` (three folders below the root, like the app's, which finds
  `models/` by going up three folders). The mode makes the repository root (where `Piloto.sln` is) the current directory, so
  `obj/...` in the logs is always relative to the root.
- It is a `WinExe`: it doesn't open a console. Redirect or pipe the output (`| Out-Host`, `> obj/tmp/log.txt`) to see the log and
  wait for the end.
- **Choosing the mode** (`Program.cs`): runs the mode of the first flag in the `Modes` list found on the command line, in the
  list's order. Without a known flag, it prints the usage with every flag and exits with **2**.
- Two flags are not modes: `--uia` (the app starts this executable as its UI Automation helper, on an MTA thread;
  with `--dry-run`) and `--fixture` (the target window that `--desktop` opens).
- **Exit code**: the value of `Environment.ExitCode` at the end of the mode. `0` passed; `1` failure or exception; `2` wrong usage or
  missing prerequisite (incomplete connection, missing key, profile screen that didn't appear, `--ui` layout); `3`
  measured result below the threshold (pixels, windows, cases); `4`–`6` specific `--wake` checks. At the end, the mode
  prints `[--flag] OK|FAIL · exit N · X s`.

## The `TestMode` base

`TestMode.cs` holds what every mode does:

- **Flag** (`Flag`) and **arguments** (`Args`, `Value(flag)` for the value after a flag).
- **Isolation**: `Run` turns on `PilotContext.Isolated`, so the run doesn't read or write the user's preferences, keys,
  environment, logs or microphone. Only the diagnostics that deliberately read the user's own connection return
  `Isolated => false`: `--models`, `--vision-probe`, `--voice-test`, `--subscription-test`, `--codex-account`.
  (`--agent-run` and `--live-run` stay isolated, but read only the chosen *model* from `preferences.json`, without writing.)
- **Exit code and report**: `Run` times the run, runs `Execute`, prints the `[flag] OK|FAIL` line and returns
  `Environment.ExitCode`. An exception outside the bar is not caught: the process ends with a failure.
- `BarMode` (in the same file) is the base of the modes that run inside the bar: `Prepare` → builds the `TestPilot` →
  `Start` (attaches the test, usually on `Shown`) → message loop until the test closes the bar. `MessageLoop => false`
  checks without showing the bar (`--mock`, `--check`, `--wake`).
- `TestPilot` (`TestPilot.cs` + one part per `*Tests.cs` file) is the bar under test: a `BarWindow` subclass that
  exposes the services' state with the tests' old names.

## Modes

"Touches" says what changes outside the process: screen (windows, captures), mouse, keyboard, Paint/apps, network. No mode touches
the system mixer or volume.

Where each piece of a mode lives: the **mode class** (derived from `TestMode`/`BarMode`, with `Flag` and `Execute`) lives in one
of the four `Modes/*.cs` files — `Modes/BarModes.cs` (the interface modes inside the bar: `--agent-test`, `--theme-test`,
`--bar-test`, `--review-test`, `--realtime-test`, `--live-test`, `--settings-test`, `--settings-nav`, `--voice-choice`,
`--state-regression`, `--ui-audit`, `--record-test`, `--guide-test`, `--tray-test`, `--ui`, `--overlay-test`),
`Modes/DesktopModes.cs` (real apps, Chrome, Paint, Calculator, `--agent-run`, `--live-run`), `Modes/ToolModes.cs`
(diagnostics) and `Modes/VoiceModes.cs` (`--mock`, `--check`, `--wake`); the **test body** is a part of `TestPilot`
in a `*Tests.cs` file, which is the file in parentheses in the table (when the mode has no body of its own, the file shown is the
`Modes/*.cs` one). A new mode must also be added to the `Modes` list in `Program.cs`.

| Flag | Class (body file) | What it proves | Touches | Requires / cautions |
|---|---|---|---|---|
| `--agent-test` | `AgentTestMode` (`AgentUiTests.cs`) | Agent mode loop with fake clients: continuation until `STATUS: done`, plan, question, idle continuations, step and time limits, Stop, mode off | Screen (bar; `obj/agent-plan.png`) | Nothing; no network |
| `--theme-test [light\|dark]` | `ThemeTestMode` (`ThemeTests.cs`) | Light/dark theme switched live; colors of the bar (4 states), Settings, the guide and the review card | Screen (captures in `obj/ui-004/`) | Nothing; the card is canceled, nothing is typed |
| `--bar-test` | `BarTestMode` (`BarUiTests.cs`) | Capsule: icons, another instance is never a target, local command typed once (into a recorder), canceling sends nothing, Markdown, link (recorder), Settings | Screen (captures in `obj/`) | Nothing; no real key |
| `--review-test` | `ReviewTestMode` (`DesktopTests.cs`) | Review: focus, cancel by voice, expired accept, stale confirmation, timeout | Screen (capture for the proposal) | Nothing; no step executed |
| `--realtime-test` | `RealtimeTestMode` (`RealtimeUiTests.cs`) | OpenAI Realtime through `connect()` with a fake socket: image, review, audio blocked during review, interruption, empty id, Stop, no key | Screen (bar, card) | Nothing; no network |
| `--live-test` | `LiveTestMode` (`LiveUiTests.cs`, `ConversationUiTests.cs`) | `connect()` wiring: second command, late events, Stop during a batch, takeover, global Esc, disarming in `execute()`; then the live conversation with a fake Gemini | **Real mouse** (takeover and `move` steps), global Esc | Mouse still; the pointer returns at the end |
| `--settings-test` | `SettingsTestMode` (`SettingsUiTests.cs`) | Settings: providers, validation, tabs, save/close, first run, remove key, Groq, encrypted Gemini card, Live conversation | Screen (Settings window) | Temporary preferences in `%TEMP%`; fake keys |
| `--settings-nav` | `SettingsNavMode` (`SettingsNavTests.cs`) | Settings by keyboard: menu, ↑/↓/Enter, Tab in visual order, Esc, question before discarding | Screen; keys posted only to its own window | Temporary preferences |
| `--voice-choice` | `VoiceChoiceMode` (`VoiceChoiceTests.cs`) | The Gemini transcriber stays chosen on the ChatGPT connection on restore, in Voice and on save | Screen (Settings) | Temporary preferences; fake key, nothing sent |
| `--state-regression` | `RegressionMode` (`RegressionTests.cs`) | The 3 state bugs of 12/16: speech doesn't cancel the agent; the transcriber survives a connection change; `cloudVoiceChoice` remembered | Screen (bar) | Temporary preferences; fake sockets |
| `--ui-audit` | `UiAuditMode` (`UiAuditTests.cs`) | Every new screen in both themes: accessible name, visible focus, contrast ≥ 4.5:1, clipped text at 100/125/150 % | Screen (report `obj/ui-004/audit.txt`; captures `obj/ui-005`, `obj/ui-006`) | Nothing |
| `--record-test` | `RecordTestMode` (`RecordTests.cs`) | WebM VP8 24 fps recording, published only on success; 10 s of the real screen within 25 s; Stop leaves no file | **Records the real screen** (temporary folder deleted) | `ffmpeg.exe` and `ffprobe.exe` on the PATH; nothing sensitive on screen |
| `--guide-test` | `GuideTestMode` (`GuideTests.cs`) | Connection guide: simulated permissions, Live route only Gemini, recommendation applied without turning on listening | Screen (`obj/setup-guide.png`) | Nothing; nothing is saved |
| `--tray-test` | `TrayTestMode` (`DesktopTests.cs`) | Tray: pointer tolerance, fixed menu items, Hide and stop, restore | Icon in the notification area | Nothing |
| `--ui` | `UiMode` (`Modes/BarModes.cs`) | Classic layout (3 boxes) and local screen preview | Screen (capture for the preview) | Nothing |
| `--overlay-test` | `OverlayTestMode` (`DesktopTests.cs`) | The annotation layer appears without changing the foreground window | Screen (layer for a moment) | Nothing |
| `--apps` | `AppsMode` (`AppsTests.cs`) | The app catalog recognizes every title and 9 open requests, without opening anything | Nothing (only reads the catalog) | Nothing |
| `--chrome` | `ChromeMode` (`AppsTests.cs`) | `--apps` + "Piloto, abra o Google Chrome." opens Chrome in the foreground with the bar visible | **Opens Chrome** (stays open) | Chrome installed |
| `--paint-drag` | `PaintDragMode` (`PaintTests.cs`) | The executor's `drag` step draws on the canvas (> 150 pixels) and releases the button | **Paint, real mouse** | Paint closed beforehand; mouse still; closes without saving. `PILOTO_DRAG_SHAPE/TOOL/WAIT/STRAIGHT/TWICE` |
| `--window-test` | `WindowTestMode` (`PaintTests.cs`) | `window` action on Calculator: maximize, restore, minimize, focus, close; the bar is never a target | **Calculator**, focus | Calculator closed beforehand; ends Calculator at the end |
| `--hints-test` | `HintsTestMode` (`PaintTests.cs`) | The agent's control hints read from Paint through UI Automation name ≥ 2 tools | **Paint** (no clicks) | Paint closed beforehand; closes without saving |
| `--desktop` | `DesktopMode` (`DesktopTests.cs`) | Bar on the real desktop: 1 s recording, local commands, review without hiding, park/restore; in the `--fixture` window: typing, UIA map, click, safe key, closed target | **Real keyboard and click** (only in the test window), focus | Mouse still; clear desktop; `ffmpeg.exe` on the PATH |
| `--picker-test` | `PickerTestMode` (`PickerTests.cs`) | A model-like click (without confirmation) on Chrome's first "Abrir perfil" card opens the profile | **Chrome, real mouse** | Chrome showing the profile screen (otherwise exit code 2); `PILOTO_REVIEW=1` keeps the confirmation |
| `--ask-test "request"` | `AskTestMode` (`AskAppTests.cs`) | Typed request through the real path with the real ChatGPT; logs status, plan, reviews (all declined) | Screen (captures **go to OpenAI**), network | ChatGPT sign-in in Codex |
| `--voice-app file.wav` | `VoiceAppMode` (`VoiceAppTests.cs`) | Spoken request through the real path (ChatGPT/Codex); bar kept out of the captures; Chrome really opens | **Chrome**, screen (captures to OpenAI), network | ChatGPT sign-in; reviews declined; `PILOTO_LOCALVOICE=1` uses local Whisper |
| `--agent-run [--sandbox paint] [--front calc] [--via-bar] "goal"` | `AgentRunMode` (`AgentRunTests.cs`) | **Restricted use.** Goal in agent mode through the real path. Without `--sandbox`, every review is declined. With `--sandbox paint`: a plain backdrop covers the screen until the model opens Paint on its own, only steps inside Paint are admitted (without confirmation; a takeover still stops everything); passes with > 2000 pixels, a drawing and Paint opened by the model. `--front calc` opens Calculator first; `--via-bar` types the goal in the bar and sends it like a person | **Real mouse and keyboard, Paint, Calculator**, screen (captures to the model), network | ChatGPT sign-in in Codex (model read from the preferences); Paint and Calculator closed; mouse still; Paint closes without saving. `PILOTO_RUN_PROVIDER=gemini` (+`GEMINI_API_KEY`), `PILOTO_BATCH_SHOTS=1` |
| `--live-run [--sandbox paint] [--stop-only]` | `LiveRunMode` (`LiveRunTests.cs`) | **Restricted use.** Live conversation acceptance: real gemini-4-live session + real agent. Case 1 a simple question; with `--sandbox paint`, case 2 a delegated drawing (`obj/paint-live.png`) and case 3 "Pare." cancels; `--stop-only` skips case 2 | Network; with the sandbox, **mouse/keyboard in Paint**; synthetic voice in `obj/live-run/` | `GEMINI_API_KEY` in the environment; ChatGPT sign-in; Microsoft Maria Desktop voice installed; Paint closed; mouse still. Audio only into a sink, never the speakers |
| `--close-test` | `CloseTestMode` (`CloseAppTests.cs`) | **Restricted use.** Opens Notepad and asks the real ChatGPT "Feche o Bloco de notas."; passes with no Notepad window | **Notepad** (counts and may close every window), network | Goes against the Notepad rule: only with no Notepad open; reviews declined |
| `--mock` | `MockMode` (`Modes/VoiceModes.cs`) | Groq and Gemini against fake servers and the Groq → Gemini fallback | Nothing (the bar doesn't appear) | Nothing; no network |
| `--check` | `CheckMode` (`Modes/VoiceModes.cs`) | Local Whisper transcribes `obj/voice.wav` with the intent "calculadora"; "confirmar" is not a request | Nothing | Local Whisper model; `obj/voice.wav` (made by `synth.ps1`) |
| `--wake` | `WakeMode` (`Modes/VoiceModes.cs`) | The wake word in `obj/wake.wav` arms the bar; approximate spellings arm it; common phrases don't | Nothing | Local Whisper model; `obj/wake.wav` (made by `wake.ps1`) |
| `--models` | `ModelsMode` (`Tools/ModelList.cs`) | Tool: model ids of the user's custom connection (GET `/models`) | Network | Custom connection configured (preferences and key read, not isolated) |
| `--vision-probe` | `VisionProbeMode` (`Tools/VisionProbe.cs`) | Tool: does the custom connection's model see a synthetic red square? | Network (no screen content) | Custom connection; `PILOTO_PROBE_MODEL` |
| `--voice-test file.wav` | `VoiceTestMode` (`Tools/SubscriptionVoiceTests.cs`) | Tool: a real audio turn (PCM16 mono 24 kHz) on ChatGPT; passes if it asks to "open Chrome" (actions only logged) | Network | ChatGPT sign-in; `PILOTO_CHATGPT_MODEL` |
| `--subscription-test` | `SubscriptionTestMode` (`Tools/SubscriptionLiveTests.cs`) | Tool: two real ChatGPT turns with synthetic images (simulated click, new color, memory) | Network | ChatGPT sign-in; `PILOTO_CHATGPT_MODEL` |
| `--codex-account` | `CodexAccountMode` (`Modes/ToolModes.cs`) | Tool: the ChatGPT account signed in to Codex and the models with vision (35 s) | Network | ChatGPT sign-in |
| `--cloud-measure` | `CloudMeasureMode` (`Tools/CloudTools.cs`) | Tool: what the cloud would receive from the clips in `obj/` and synthetic noise, with and without `CloudGate`; always exits 0 | Nothing (nothing is sent) | Clips in `obj/` (optional) |
| `--gemini-test file.wav…` | `GeminiTestMode` (`Tools/CloudTools.cs`) | Tool: one real Gemini transcription per file (text and time) | Network | `GEMINI_API_KEY` (otherwise exit code 2) |

The automated tests run through xUnit in `tests/Piloto.Tests` (`dotnet test`). See also [docs/testing.md](../../docs/testing.md).

## General cautions

- **Never use Notepad as a target.** The safe targets are Paint, Calculator and the `--fixture` window. The only
  exception is `--close-test`, which is for restricted use.
- **Paint closes without saving**: the modes that use it end its processes (no dialog, no file) and refuse
  to start if a Paint is already open (they never touch the user's Paint). The same goes for Calculator.
- **Mouse still** during the real desktop modes (`--live-test`, `--paint-drag`, `--window-test`, `--hints-test`,
  `--desktop`, `--picker-test`, `--agent-run`, `--live-run`): a movement counts as a takeover and stops the test.
- **The real system volume is never changed**: no mode touches the mixer; voice audio goes to an in-memory sink.
- **API keys** only through the app (encrypted preferences) or the environment (`GEMINI_API_KEY`); never on the command line
  or in the log (the modes print only events, sizes and times). The isolated modes use fake keys.
- **Diagnostics never approve** a real model action: every review is declined (only a person approves).
- **Temporary files**: run with `TEMP`/`TMP` pointing to `obj/tmp`; the temporary preferences and the recordings use the temporary
  folder.
- Captures and logs go to `obj/` (`obj/ui-004`, `obj/ui-005`, `obj/ui-006`, `obj/live-run`, `obj/*.png`).

## Files

| File | Contents |
|---|---|
| `Program.cs` | Entry point: mode list, choice by flag, `--uia` and `--fixture`, usage with exit code 2 |
| `TestMode.cs` | The `TestMode` (isolation, arguments, exit code, report) and `BarMode` (modes inside the bar) bases |
| `TestPilot.cs` | The bar under test: members with the old names over the services (Connection, Voice, Agent, Conversation, Actions) |
| `TestFailureException.cs` | Exception of a failed check |
| `GlobalUsings.cs` | `using static` of `Win32`, `DesktopWindows` and `CapsuleBar` |
| `Modes/BarModes.cs` | Interface modes (bar, Settings, theme, audit, recording, guide, tray, `--ui`, `--overlay-test`) |
| `Modes/DesktopModes.cs` | Real desktop modes (apps, Chrome, Paint, Calculator, agent, live conversation, close, profiles, request, voice, `--desktop`) |
| `Modes/ToolModes.cs` | Diagnostic tools (`--models`, `--vision-probe`, `--voice-test`, `--subscription-test`, `--codex-account`, `--cloud-measure`, `--gemini-test`) |
| `Modes/VoiceModes.cs` | Voice modes without showing the bar (`--mock`, `--check`, `--wake`) |
| `AgentRunTests.cs` | `TestAgentRun` (`--agent-run`) and the Paint sandbox view |
| `AgentUiTests.cs` | `TestAgent` (`--agent-test`) |
| `AppsTests.cs` | `TestApps` (`--apps`, `--chrome`) |
| `AskAppTests.cs` | `TestAskApp` (`--ask-test`) |
| `BarUiTests.cs` | `TestBar` (`--bar-test`) |
| `CloseAppTests.cs` | `TestCloseApp` (`--close-test`) |
| `ConversationUiTests.cs` | The live conversation checks of `--live-test` |
| `DesktopTests.cs` | `TestOverlay`, `TestReview`, `TestTray`, `TestDesktop`, `Fixture`, `ForceForeground`, `ProposeModel` |
| `GuideTests.cs` | `TestGuide` (`--guide-test`) |
| `LiveRunTests.cs` | `TestLiveRun` (`--live-run`), synthetic voice and the observed socket |
| `LiveUiTests.cs` | `TestLive` (`--live-test`), fake live client and counting Codex |
| `PaintTests.cs` | `PaintSession` and the Paint helpers; `TestPaintDrag`, `TestWindow`, `TestHints` |
| `PickerTests.cs` | `TestPicker` (`--picker-test`) |
| `RealtimeUiTests.cs` | `TestRealtime` (`--realtime-test`) |
| `RecordTests.cs` | `TestRecord` (`--record-test`) |
| `RegressionTests.cs` | `TestRegression` (`--state-regression`) |
| `SettingsNavTests.cs` | `TestSettingsNav` (`--settings-nav`) |
| `SettingsUiTests.cs` | `TestSettings` (`--settings-test`) |
| `ThemeTests.cs` | `TestTheme` (`--theme-test`) |
| `UiAuditTests.cs` | `TestUiAudit` (`--ui-audit`) |
| `UiShots.cs` | Interface captures (`SnapBar`, `SnapWindow`) and bar states for `--theme-test` and `--ui-audit` |
| `VoiceAppTests.cs` | `TestVoiceApp` (`--voice-app`) |
| `VoiceChoiceTests.cs` | `TestVoiceChoice` (`--voice-choice`) |
| `Tools/CloudTools.cs` | `Scenarios.CloudMeasure` (`--cloud-measure`) and `Scenarios.GeminiSmoke` (`--gemini-test`) |
| `Tools/ModelList.cs` | `Scenarios.ModelList` (`--models`) |
| `Tools/SubscriptionLiveTests.cs` | `Scenarios.SubscriptionLive` (`--subscription-test`) |
| `Tools/SubscriptionVoiceTests.cs` | `Scenarios.SubscriptionVoice` (`--voice-test`) |
| `Tools/VisionProbe.cs` | `Scenarios.VisionProbe` (`--vision-probe`) |

Scripts (not `.cs`): `synth.ps1` makes `obj/voice.wav` ("Piloto, abra a calculadora.") and `wake.ps1` makes
`obj/wake.wav` ("Piloto."), both with the Windows pt-BR voice; run them from the repository root.
