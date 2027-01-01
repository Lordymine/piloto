# Testing Piloto

There are two projects, with different roles:

| Project | What it is | Where it runs | Touches the machine? |
|---|---|---|---|
| [`tests/Piloto.Tests`](../tests/Piloto.Tests/README.md) | xUnit v3 (Microsoft.Testing.Platform): behavior scenarios, rules, and clients tested against fake servers | `dotnet test`, on your machine and in CI | No (details below) |
| [`tests/Piloto.DesktopTests`](../tests/Piloto.DesktopTests/README.md) | An executable (`WinExe`) with the modes that use the screen, mouse, keyboard, Paint or real accounts | By hand, on your machine; **never in CI** | Yes |

`Piloto.exe` contains no test code. The tests see the app's `internal` members through `InternalsVisibleTo`.

## `tests/Piloto.Tests` — what `dotnet test` proves

It covers the app's behavior scenarios (`Scenarios.Case` blocks with their `Check` assertions), the rules (guard, steps,
shortcuts, languages, preferences, status texts), and the model and voice clients against fake servers and sockets.

```powershell
dotnet test                              # from the repo root; ~30 s; 398 tests and 8,685 checks (0.0.1-alpha)
```

- **The counts:** 398 tests = 246 scenario blocks (the rows of the `ScenarioTests.Block` theory) + 152 tests from the
  other xUnit classes (`StatusTextTests` 80, `LiveClientBaseTests` 31, `CloudSpeechProviderTests` 12,
  `PreferenceMigrationTests` 11, `WebSocketTransportTests` 8, `PilotoUpdatesTests` 6, `ActionHandlerTests` 3,
  `AppAssemblyTests` 1). The 8,685 checks are the sum of the `Check` calls across the 246 blocks (the check-count lines
  in the TRX); ordinary xUnit tests use `Assert` and are not counted there.
- The TRX is always written to `obj/test-results/scenarios.trx`. Each block writes its block, check-count and, on
  failure, error lines there. A block with no checks fails.
- Fixtures live in `tests/fixtures/` (images, shortcut cases, the Gemini wire format, per-language samples, and a
  recorded desktop run).
- Nothing here uses the external network, a real key, or moves the pointer. The local dependencies that do exist: the
  audio mixer (it only reads the master volume and changes a silent session owned by the test, restored at the end;
  with no audio output, the check is skipped), DPAPI (on a temporary preferences file), Tesseract
  (`models/tessdata/eng.traineddata`), a loopback WebSocket, and environment variables swapped for sample values and
  restored.
- The OCR model: `pwsh -NoProfile -File tools/Get-Tessdata.ps1` (CI does the same in `.github/workflows/quality.yml`).

### Running only part of the suite

- **One xUnit class:** `dotnet test --project tests/Piloto.Tests/Piloto.Tests.csproj --filter-class <class>`, for
  example `Piloto.Tests.CloudSpeechProviderTests` (the cloud transcriber contract). Classes and files:
  `LiveClientBaseTests`, `WebSocketTransportTests` and `CloudSpeechProviderTests` are in `Xunit/HierarchyTests.cs`;
  `ActionHandlerTests`, `PreferenceMigrationTests`, `StatusTextTests`, `AppAssemblyTests`, `PilotoUpdatesTests` and
  `ScenarioTests` each live in the file of the same name in `tests/Piloto.Tests/Xunit/` (full table in the project
  README). The same works with the executable: `bin/Tests/net10.0-windows10.0.19041.0/Piloto.Tests.exe
  -class Piloto.Tests.CloudSpeechProviderTests`.
- **Scenario blocks cannot be run separately:** the 246 blocks are rows of a single theory (`ScenarioTests.Block`), so
  they all run together with `dotnet test` (~30 s). The voice blocks are in `CloudSpeechCases.cs`, `SpeechTests.cs`,
  `EarlyTranscriptionCases.cs` and `ConversationCases.cs`.
- A filtered `dotnet test` rewrites `obj/test-results/scenarios.trx` with only what ran.
- **Voice only, end to end:** `--mock` (Groq and Gemini against fake servers, and the fallback between them), `--check`
  (local Whisper), `--wake` (wake word), `--voice-choice` and `--state-regression`, one per run, with no network or
  key; with a real key, `--gemini-test file.wav` and `--live-run`.

## `tests/Piloto.DesktopTests` — the desktop modes

```powershell
dotnet build tests/Piloto.DesktopTests/Piloto.DesktopTests.csproj
bin/DesktopTests/net10.0-windows10.0.19041.0/Piloto.DesktopTests.exe --bar-test | Out-Host; $LASTEXITCODE
```

It is a `WinExe`: pipe the output (`| Out-Host` or `> obj/tmp/log.txt`) to see the log and wait for it to finish. Exit
codes: `0` passed, `1` failed, `2` wrong usage or a missing prerequisite, `3` result below the threshold, `4`–`6` only
for `--wake`. Each mode ends with the line `[--flag] OK|FAIL · exit N · X s`.

The `TestMode` base class turns on isolated mode (`PilotContext.Isolated`): the mode neither reads nor writes your
preferences, keys, logs or microphone. The exceptions are marked in the tables.

### Modes with no requirements (they run while you use the machine)

| Flag | What it proves |
|---|---|
| `--agent-test` | Agent-mode loop with fake clients: continuation until `STATUS: done`, plan, question, step and time limits, Stop |
| `--theme-test [light\|dark]` | Live theme switch; colors of the bar (4 states), Settings, the guide and the review card (screenshots in `obj/ui-004/`) |
| `--bar-test` | The capsule: icons, another instance is never a target, a typed local command runs once, cancel sends nothing, Markdown, Settings |
| `--review-test` | Review: focus, cancel by voice, expired approval, stale confirmation, timeout; nothing is executed |
| `--realtime-test` | OpenAI Realtime with a fake socket: image, review, interruption, Stop, refusal without a key |
| `--settings-test` | Full Settings: validation, save and close, first run, (fake) keys, Groq, Gemini, live conversation |
| `--settings-nav` | Settings by keyboard (menu, arrows, Tab, Esc, the prompt to discard an unsaved connection) |
| `--voice-choice` | The Gemini transcriber stays selected on the ChatGPT connection |
| `--state-regression` | Three shared-state bugs: speaking in the live conversation does not cancel the agent; the transcriber survives a connection change; the cloud choice is remembered |
| `--ui-audit` | Accessible name, visible focus, contrast ≥ 4.5:1 and no clipped text at 100/125/150 % on every screen, in both themes |
| `--guide-test` | Connection guide with simulated permissions; the recommendation is applied without starting to listen |
| `--tray-test` | Tray menu: pointer tolerance, updates (when running from `bin/`, the item says they only exist in the installed version), Hide and stop, restore |
| `--ui` | Classic layout and the local screen preview (nothing is sent) |
| `--overlay-test` | Annotations appear without taking focus from the app in front |
| `--apps` | The app catalog recognizes every title and 9 open requests, without opening anything |
| `--mock` | Groq and Gemini against fake servers, and the fallback between them |
| `--check` | Local Whisper transcribes `obj/voice.wav` ("calculadora"); "confirmar" does not become a request. Requires `models/base.bin` and `synth.ps1` |
| `--wake` | Wake word in `obj/wake.wav`; close spellings arm it, common phrases do not. Requires `models/base.bin` and `wake.ps1` |
| `--cloud-measure` | What the cloud would receive from the clips in `obj/`, with and without the quota filter; always exits 0 |

### Modes that use the mouse, keyboard or real apps

Keep the mouse still and the desktop free while they run.

| Flag | What it proves | Precautions |
|---|---|---|
| `--live-test` | `connect()` wiring: resume by mouse, global Esc, late events; then the live conversation with a fake Gemini | Really moves the pointer (puts it back at the end) |
| `--desktop` | 1 s recording, local commands, review; in the `--fixture` helper window: typing, accessibility map, click, safe key, closed target blocked | Real keyboard and clicks only in the test window; FFmpeg. Brings the test window to the front even when another app is in the foreground (`ForceForeground`: `AttachThreadInput` + `BringWindowToTop`) |
| `--record-test` | 10 s WebM recording (VP8, 24 fps) of the real screen; Stop leaves no file | Records the screen (temporary folder deleted); FFmpeg and ffprobe |
| `--paint-drag` | The `drag` step draws more than 150 pixels in Paint and releases the button | Close Paint first; it closes **without saving** |
| `--window-test` | The `window` action on Calculator: maximize, restore, minimize, focus, close; the bar is never a target | Close Calculator first |
| `--hints-test` | The agent's accessibility hints name Paint tools (no clicks) | Close Paint first; it closes without saving |

### Modes with a real account or key (network, restricted use)

They use your connection: they may incur charges and send screenshots to the provider. Run them only when your change
touches that path.

| Flag | What it proves | Requires |
|---|---|---|
| `--agent-run --sandbox paint --via-bar "goal"` | **Agent acceptance.** The goal is typed into the bar the way a person would; a backdrop covers the screen until the model opens Paint, and only steps inside Paint are allowed. Passes when the model draws more than 2,000 pixels | ChatGPT sign-in through Codex; Paint and Calculator closed; mouse still; Paint closes without saving |
| `--live-run [--sandbox paint] [--stop-only]` | Real `gemini-4-live` with the real agent and a synthetic voice: question, delegated drawing, "Pare." cancels | `GEMINI_API_KEY`, ChatGPT sign-in, Microsoft Maria voice; audio only into a sink |
| `--ask-test "request"`, `--voice-app file.wav` | A typed or spoken request through the real path (reviews are always declined; `--voice-app` opens Chrome) | ChatGPT sign-in |
| `--voice-test`, `--subscription-test`, `--codex-account` | Real ChatGPT turns, account and vision models (not isolated) | ChatGPT sign-in |
| `--models`, `--vision-probe` | Models of the custom connection (not isolated) | A configured custom connection |
| `--gemini-test file.wav…` | Real Gemini transcription | `GEMINI_API_KEY` |
| `--picker-test` | The model clicks the first "Open profile" card in Chrome | Chrome on the profile picker |
| `--chrome` | `--apps`, then "Piloto, abra o Google Chrome." opens Chrome in the foreground | Opens Chrome and leaves it open |
| `--close-test` | Asks ChatGPT to close Notepad | **Do not use**: it opens Notepad, which breaks the rule below |

The full table (class and file of each mode, `PILOTO_*` variables) is in the
[project README](../tests/Piloto.DesktopTests/README.md).

## Precautions (apply to every mode)

- **Never use Notepad** as a test target: it may have the user's text open. `--close-test` exists but must not be run.
- **Paint always closes without saving.** Close Paint (and Calculator) before the modes that open them.
- **Keep the mouse still** during the real desktop modes: moving the mouse means "the user took back control" and
  pauses the action.
- **The real volume is never changed.** No mode touches the mixer; the volume tests in `dotnet test` use their own
  silent session and restore the state.
- **API keys** only through the app (DPAPI) or an environment variable; never in a repository file, a log or test
  output.
- **TEMP/TMP** pointing to `obj/tmp` during the suite, so nothing ends up outside the repository:
  `$env:TEMP = "$PWD\obj\tmp"; $env:TMP = $env:TEMP`.
- **Never close the user's app.** Build and run the tests in `bin/Agent`, `bin/Tests` and `bin/DesktopTests`;
  `Start.cmd` uses `bin/Release`.

## The full suite (before a commit that changes behavior)

1. `dotnet build Piloto.sln` — 0 warnings, 0 errors.
2. `dotnet test` — 0 failures.
3. Modes with no requirements: `--apps --agent-test --theme-test --bar-test --review-test --realtime-test --live-test
   --settings-test --record-test --tray-test --guide-test --overlay-test --ui --wake --check --mock --settings-nav
   --ui-audit --voice-choice --state-regression` (one per run), all with exit code 0.
4. Real desktop: `--paint-drag --window-test --hints-test --desktop`.
5. If you changed the agent, the actions or the guard: the Paint acceptance run,
   `--agent-run --sandbox paint --via-bar "Draw a colorful house with a roof, a door, two windows and a sun in Paint"`.

For a change that only touches comments or documentation: compare the IL of `Piloto.dll` with the previous commit's
and run a sample of the modes.
