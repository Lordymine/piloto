# Style rule exceptions

The rules (`CONTRIBUTING.md`): **method ≤ 60 lines** (target 40), **file ≤ 400 lines**, **line ≤ 140 characters**,
**zero warnings** from the compiler and the analyzers. Everything outside them is listed here, with the reason. A
method's lines run from the first line of the declaration (without the `///`) to the last; files and lines count the
whole `.cs` file.

## App code (`src/Piloto`)

| Rule | Status | Exception |
|---|---|---|
| Methods > 60 lines | 0 | — |
| Files > 400 lines | 1 | `Compat/Unicode17.cs` |
| Lines > 140 characters | 0 | — |
| Warnings | 0 (`TreatWarningsAsErrors`) | suppressions below |

- **`Compat/Unicode17.cs`**: tables generated from UCD 17.0.0 (Cased, Case_Ignorable, simple lowercase, L, Lu, Ll, Mn,
  N) that reproduce JavaScript's `toLowerCase` and `\p{…}`. They are data, not logic: the file is not edited by hand (a
  new Unicode version replaces the whole tables from the UCD), and splitting it into pieces helps neither reading nor
  checking it.

## Tests (`tests/`)

The method and file limits apply to the app. In the tests, these are exceptions:

- **UI scripts** (`TestPilot.TestSettings`, `ConversationChecks`, `TestLive`, `TestLiveRun`, `TestAgentRun`,
  `TestUiAudit`, `TestAgent`, `TestBar`, `TestDesktop`… in `tests/Piloto.DesktopTests`): each one is a sequence of
  steps against the same live bar, with local state shared between the stages (the open window, the pending proposal,
  the fake client). Splitting them into smaller methods forces that state to be passed along without making the script
  any clearer; the script reads top to bottom like the manual case it automates.
- **`Scenarios.Register`** (`tests/Piloto.Tests/Scenarios.cs`): the ordered list of scenario blocks, one `Case(...)`
  line per block. The order is the TRX order; splitting it would only scatter the list.
- **Long scenario blocks** (`Scenarios.JsText`, `CloudProviders`, `SpeechRouterCases`, `VolumeMixer`…): each one walks
  through a whole contract in order, with the test doubles declared in the same file.
- **Case files over 400 lines** (`GeminiCases`, `SubscriptionCases`, `LocalVisionCases`, `LocalCommandClientCases`,
  `RealtimeLiveTests`, `OperatorTests`, `Xunit/HierarchyTests`): the blocks share test doubles (fake sockets, fake
  Codex) declared in the same file.
- **Lines over 140 characters**, all of them single-line test JSON in raw strings (the exact text that goes over the
  wire and is compared byte for byte).

## Warning suppressions (all with a reason in the code or in `.editorconfig`)

| Where | Rule | Reason |
|---|---|---|
| `CapsuleBar`, `CapsuleCanvas`, `MicButton`, `TrayMenu` | CA1001 | The controls and timers belong to the window and are disposed with it (`FormClosed`) |
| `WindowsControls.Exchange<T>` | CA1001 | The timer is disposed in `Finish`, which always runs once |
| `tests/**` (`.editorconfig`) | CA1861 | Constant array as an argument: in the tests it is the expected value written in the `Check` itself and runs once |
| `tests/**` (`.editorconfig`) | CA1507 | False positive: keys from the preferences file (`"cloudVoice"`, `"pointerMode"`) match member names |
| Visibility test double (tests) | CA1513 | The message "Object has been destroyed" is the one expected by the contract under test |
| `HierarchyTests` | CA5350 | SHA-1 in the WebSocket handshake (required by the protocol) |
