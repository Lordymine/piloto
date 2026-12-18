# Piloto.Tests

Piloto's deterministic tests: they run without a network, without an API key and without touching the real desktop.
The project uses xUnit v3 on Microsoft.Testing.Platform (`global.json` picks the runner) and covers three things:

- **Behavior scenarios**: `Case(name, body)` blocks of the `Scenarios` class, each with its own checks
  (`Check`). They cover the bar, the model clients, the action guard, agent mode, the sandbox, volume, cloud
  transcription, the live conversation and the rest of the app's behavior.
- The app's **rules**: action guard, step validation, shortcuts, languages, preferences, status texts.
- **Clients with fake servers**: gateways, Realtime, Gemini Live, Codex/ChatGPT, cloud transcribers and
  local services talk to scripted `HttpMessageHandler`s, fake sockets or a WebSocket on loopback.

See also [docs/testing.md](../../docs/testing.md).

## How to run

```sh
dotnet test                      # at the repository root
```

- `dotnet test` always writes the TRX to `obj/test-results/scenarios.trx` (arguments in `Piloto.Tests.csproj`).
- The fixtures live in `tests/fixtures/`: `images/*.jpg`, `shortcut-cases.json`, `gemini-wire.json`,
  `language-examples.json` and `desktop-run/` (`run.json` and `cut.json`).
- The build goes to `bin/Tests/net10.0-windows` (three folders below the root, like the app). The root is found by walking up to
  `Piloto.sln` (`TestEnvironment`), and becomes the current directory before each test, so that relative paths such as
  `tests/fixtures` work.
- One xUnit class at a time: `dotnet test --project tests/Piloto.Tests/Piloto.Tests.csproj --filter-class
  Piloto.Tests.<Class>`.

## Isolation

Before each block (and each test of the classes that need it), `TestEnvironment.IsolateScenarios()` makes the root the
current directory and isolates the process: no saved key (the cloud transcription keys stay empty), no real
environment (`Providers.IsolatedEnv` empty, `PilotContext.Isolated`), none of the user's preferences and no
remote server (`ChatRequests.LoopbackOnly`: the fake servers exist only on loopback).

## Blocks and the TRX lines

A **block** (`Scenarios.Block`) is a name and a body. `Scenarios.Register()` (in `Scenarios.cs`) registers the blocks in
order with `await Case("name", Method);`; the body calls `Check(ok, name)`, which counts a check or throws.

`Xunit/ScenarioTests.cs` turns each block into an xUnit test (`Block(index)`, displayed with the block's name) and runs them
one at a time, in registration order. Each test writes to its output, which goes to the TRX:

```
block: <block name>
checks: <number of Check calls>
error: <type: message>            (only when it failed)
```

A block that ends without any check fails with `error: block without checks`.

### How to add a block

1. Write a static method in `partial class Scenarios`, in a new file or in the file of the subject
   (`static void Method()` or `static async Task Method()`), with one or more calls to `Check(condition, "description")`.
2. Register it in `Scenarios.Register()`: `await Case("name", Method);`.
3. If the block reads files, put them in `tests/fixtures/` and use paths relative to the root.

## The xUnit classes

All the xUnit classes live in `Xunit/` (the other classes of the project are parts of `Scenarios` or test doubles).

| Class | File | What it checks |
|---|---|---|
| `ScenarioTests` | `Xunit/ScenarioTests.cs` | Runs the `Scenarios` blocks in order, one test per block |
| `StatusTextTests` | `Xunit/StatusTextTests.cs` | English statuses shown in Portuguese, English untouched |
| `LiveClientBaseTests` | `Xunit/HierarchyTests.cs` | The `LiveClientBase` contract (close, fail) and that every `ILiveClient` derives from the base |
| `CloudSpeechProviderTests` | `Xunit/HierarchyTests.cs` | The `CloudSpeechProvider` contract (no key, short and long 429, classified refusal) |
| `WebSocketTransportTests` | `Xunit/HierarchyTests.cs` | `WebSocketTransport` with a WebSocket on loopback (open, send, close, refuse) |
| `PreferenceMigrationTests` | `Xunit/PreferenceMigrationTests.cs` | `groq`, `cloudVoice`, `cloudVoiceChoice` survive a save |
| `PilotoUpdatesTests` | `Xunit/PilotoUpdatesTests.cs` | The update cycle of the installed app with a fake feed |
| `ActionHandlerTests` | `Xunit/ActionHandlerTests.cs` | One handler per accepted action, and the guard policy |
| `AppAssemblyTests` | `Xunit/AppAssemblyTests.cs` | `Piloto.exe` has no test types |

The sum of the TRX `checks:` lines is the total number of scenario `Check` calls; the regular xUnit classes use `Assert` and
don't count toward that sum.

## Relation to Piloto.DesktopTests

Every `.cs` of this project **outside `Xunit/`** is also compiled into `tests/Piloto.DesktopTests`
(`Link="Scenarios\..."`). That is why the test doubles here (`Scenarios.FakeGeminiSocket`, `Scenarios.FakeRealtimeSocket`,
`Scenarios.MockCodex`, `CloudSpeechFakes`, `ISandboxView`/`SandboxRules`, `TestEnvironment`) are reused by the
desktop modes (UI, regressions, `--mock`, `--agent-run --sandbox paint`). The tests in `Xunit/` belong to this project only.

## Files

| File | What it proves |
|---|---|
| `AgentTests.cs` | Agent mode: prompt, the `plan` field and the round limit; without it the clients don't change. |
| `AnnotationTests.cs` | Labels, the annotation batch and marks in the accent color. |
| `BarBoundsTests.cs` | Command bar bounds (compact, screen edge, another screen, small screen). |
| `ChatClientTests.cs` | Null replies, malformed arguments, truncated JSON, closed client. |
| `ChatCompletionsTests.cs` | Request shape, history and duplicate calls (OpenRouter and Chat Completions). |
| `ChatStreamCases.cs` | SSE streaming of the gateways. |
| `ChatStreamTests.cs` | Support for the open-stream cases (body controlled by the test, SSE/JSON responses). |
| `CloudSpeechCases.cs` | Groq and Gemini against fake servers, the cloud filter, fallback and preferences. |
| `CloudSpeechFakes.cs` | Scripted transcription server and the `--mock` self-check (used by DesktopTests). |
| `CodexEnvironmentTests.cs` | Codex starts without the environment's API keys. |
| `CodexProtocolTests.cs` | Ids, ignored lines, unsupported requests, close and timeout of the Codex protocol server. |
| `ControlGuardTests.cs` | Control map: normalization and private labels. |
| `ConversationCases.cs` | Live conversation (voice and tools) over a fake Gemini socket. |
| `CoreTests.cs` | Fast path and malformed batches; Chinese scripts and Whisper tokens. |
| `LocalCommandClientCases.cs` | Portuguese preview only in the bar, JSON with a repeated key, logical scales, BOM, text as in JS, audio review generations. |
| `LocalCommandTests.cs` | Shortcuts, language ids and the control map. |
| `DesktopRunTests.cs` | A recorded desktop run (`tests/fixtures/desktop-run`) stays valid for the step validator. |
| `EarlyTranscriptionCases.cs` | Early transcription in the gateways and LocalVision. |
| `ExtendedKeysTests.cs` | Navigation keys marked as extended in SendInput. |
| `GatewayClientTests.cs` | Vercel and custom gateway clients, and the Whisper shortcuts routed through Vercel. |
| `GatewayTests.cs` | Accepted and refused gateway URLs; stream refusals read byte by byte. |
| `GeminiCases.cs` | Gemini Live over a fake socket (`FakeGeminiSocket`). |
| `GlobalUsings.cs` | Global usings of the app's namespaces, also in DesktopTests. |
| `I18nTests.cs` | Korean, Chinese, prompts, notices, static texts and Portuguese. |
| `InputGuardTests.cs` | Control drift, gamepad, pointer mode defaults, realignment. |
| `LanguageExampleTests.cs` | The command examples of each language (`tests/fixtures/language-examples.json`). |
| `LanguageTests.cs` | Language catalog, quick phrases and key chords. |
| `LocalServicesCases.cs` | Null/malformed metadata and transcription errors of the local services. |
| `LocalServicesTests.cs` | Local services and local vision against a loopback fake server. |
| `LocalVisionCases.cs` | Local vision, Ollama and local models (and the LocalVision cases of early transcription and shortcuts). |
| `MarkdownTests.cs` | The Markdown subset of the bar's replies. |
| `MiniCpmCases.cs` | MiniCPM over a fake socket. |
| `OnboardingCases.cs` | Permissions, voice on OpenRouter, voice preparation; lines of the Codex server. |
| `OperatorTests.cs` | Operator actions, the agent's hints and the sandbox with a simulated desktop. |
| `PickerWatchTests.cs` | Choosing in the app picker doesn't count as a takeover. |
| `Piloto.Tests.csproj` | The test project (output, runner and TRX arguments). |
| `PointerPatchTests.cs` | The after-review comparison ignores the user's pointer; used by `LocalCommandClientCases.cs`. |
| `PointingTests.cs` | Pointing by OCR with an isolated Tesseract. |
| `PreferencesTests.cs` | Credentials and settings; the preferences file with DPAPI in a temporary folder. |
| `RealtimeLiveTests.cs` | Realtime client over a fake socket (`FakeRealtimeSocket`). |
| `ReviewTests.cs` | Review capture and detection of a changed target. |
| `Sandbox.cs` | `ISandboxView` and `SandboxRules`: the test sandbox, also used by DesktopTests. |
| `Scenarios.cs` | Block registration (`Register`), `Block`/`Ran`, `Case`, `Check` and `Run`. |
| `SerialContext.cs` | A single-thread context for the subscription cases and DesktopTests' real turns. |
| `SetupTests.cs` | The providers' key pages and the screen and microphone permission check. |
| `ShortcutTests.cs` | Local shortcuts against `tests/fixtures/shortcut-cases.json`, with the Windows differences. |
| `SpeechTests.cs` | PCM/WAV, speech detection and early transcription. |
| `StepGuardTests.cs` | Action guard with a fake platform adapter. |
| `SubscriptionCases.cs` | ChatGPT client over a fake Codex (`MockCodex`). |
| `TestEnvironment.cs` | Finds the repository root and isolates the tests (`IsolateScenarios`). |
| `ThemeTokenTests.cs` | WCAG contrast of the tokens, bundled fonts and recent requests. |
| `VisibilityTests.cs` | Window lifecycle and the visibility case of onboarding. |
| `VolumeTests.cs` | Volume mixer (fake; the real one only on the test's own session), the volume action and shortcuts. |
| `WindowsControlsTests.cs` | Handshake of the controls helper without UI Automation. |
| `WireTests.cs` | What goes over the wire to Gemini matches the `tests/fixtures/gemini-wire.json` fixture, except for the Windows instructions. |
| `Xunit/ActionHandlerTests.cs` | One `StepHandler` per action accepted by `StepRules`, and the guard policy from before the handlers. |
| `Xunit/AppAssemblyTests.cs` | `Piloto.exe` carries no test types or methods. |
| `Xunit/HierarchyTests.cs` | Three xUnit classes: `LiveClientBaseTests`, `WebSocketTransportTests` (WebSocket on loopback) and `CloudSpeechProviderTests`, the contracts of the bases. |
| `Xunit/PilotoUpdatesTests.cs` | The update cycle of the installed app (`PilotoUpdates`) with a fake feed, and the paths of the app running from the repository (`Installation`). |
| `Xunit/PreferenceMigrationTests.cs` | The `groq`, `cloudVoice` and `cloudVoiceChoice` keys of the preferences file survive. |
| `Xunit/ScenarioTests.cs` | Runs each `Scenarios` block as an xUnit test and writes the `block:`/`checks:` lines to the TRX. |
| `Xunit/StatusTextTests.cs` | English statuses shown in Portuguese on the bar, English untouched. |
