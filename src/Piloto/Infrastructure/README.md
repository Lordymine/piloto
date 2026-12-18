# Infrastructure — cross-cutting services: translation, languages, logging, permissions and updates

Namespace `Piloto.Infrastructure`.

## What it does
Small services the rest of the app uses that do not belong to a single feature: UI translation (`I18n`, with Portuguese),
the catalog of speech languages and quick commands (`Languages`), translation of the English status lines (`StatusText`),
the local diagnostic log (`DiagnosticLog`), the permission state and the dialog that tests the screen and microphone (`Permissions`) and the
update check (`UpdateService`): through Velopack against the Piloto releases (`PilotoUpdates`) when the app was
installed by the Setup (`Installation`); running from `bin/` there are no updates. Also the app version (`AppVersion`) and the
preferences file (`Preferences`: `preferences.json`, read and written by `PilotContext`).

## Depends on
- `App` — `PilotService` (base of `UpdateService`); `DiagnosticLog` does not depend on App (`Isolation`)
- `Actions` — `Plan` (the step returned by `Languages.Quick`)
- `Compat` — `Js` (text normalization with JavaScript semantics)
- `Bar` — `BarStyle` (theme of the permissions dialog)
- `Connection` — `Providers.ProcessEnv` (environment for `Permissions.Of`)
- Velopack (`UpdateManager`, `GithubSource`) — installation and updates of the installed app
- Embedded resources `piloto.i18n`, `piloto.i18n.pt`, `piloto.catalog`, `piloto.phrases`; NAudio (microphone sample)

## Used by
- `Actions`, `Agent`, `Conversation`, `Voice` — `DiagnosticLog` (through `PilotContext.Log`), `Languages`, `I18n`
- `App` — `PilotContext`/`PilotService` (log, translation, `Preferences`), tray and window (`UpdateService`)
- `Actions/PointerTolerance`, `Connection` and the tests — `Preferences` (preferences file)
- `Bar` — `StatusText` (status line), `I18n`, `Languages.Examples`
- `Settings` — `I18n`, `Languages`, `Permissions` (Permissions section), `UpdateService` (General)
- `Connection`, `Models`, `Ui`, `Local`, `Desktop` — `I18n` and `Languages` (messages and language)

## Files
| File | Contents |
|---|---|
| `AppVersion.cs` | `AppVersion.Current`: the assembly's informational version (from `<Version>` in `Directory.Build.props`) |
| `DiagnosticLog.cs` | `DiagnosticLog`: local log in `%LOCALAPPDATA%\SkydiveWindows\logs` (the day's text + "target changed" PNGs), 7 days |
| `I18n.cs` | `I18n`: translation catalog (Korean, Chinese and `pt`), `Tr`/`Translate` and `Apply`, which translates windows and menus |
| `Installation.cs` | `Installation`: was the app installed by the Velopack Setup? (`Manager`, `IsInstalled`), the `Lordymine/piloto` repository and the model folders (`Models`, `Tessdata`) |
| `Isolation.cs` | `Isolation`: the switch for the tests' isolated mode (`PilotContext.Isolated` reads and writes it here; `DiagnosticLog` checks it) |
| `Languages.cs` | `Languages`: speech languages, Whisper tokens, the prompt's language instruction and quick commands without a model |
| `PilotoUpdates.cs` | `DialogOptions`, `IUpdateCheck` (what `UpdateService` drives), `IReleaseFeed`/`VelopackFeed` and `PilotoUpdates`: the update cycle of the installed app with its dialogs |
| `Preferences.cs` | `Preferences`: the file `%LOCALAPPDATA%\SkydiveWindows\preferences.json` (`Load`, atomic `Save`) |
| `Permissions.cs` | `Permissions`: input/screen/microphone state per platform and the "Piloto • Permissões" dialog |
| `StatusText.cs` | `StatusText`: translates the known English status texts for the interface |
| `UpdateService.cs` | `UpdateService`: creates `PilotoUpdates` in the installed app and wires it to the tray, Settings and the `automaticUpdates` preference |

## Things to watch
- Log: only in `%LOCALAPPDATA%\SkydiveWindows\logs\piloto-YYYYMMDD.log` (+ crop PNGs). It never records API keys,
  model answers, transcribed speech or the text of `type` steps (only lengths). It records the request typed in the bar, the
  batch's steps and the reason for stopping. Tests (`PilotContext.Isolated`) do not write.
- The permission tests discard the capture and the microphone sample; nothing is saved or sent.
- Running from `bin/` there are no updates: `UpdateService.Available` is false and the tray and Settings say so.
- Updates of the installed app: `PilotoUpdates` with Velopack's `UpdateManager` and
  `GithubSource("https://github.com/Lordymine/piloto", prerelease: true)`. It downloads only
  after "Download update" and restarts only on "Restart and install" with no active session (`ApplyUpdatesAndRestart`).
  `Program.Main` turns off automatic apply at startup (`SetAutoApplyOnStartup(false)`), because the
  `--uia`/`--ocr` helpers also launch `Piloto.exe`.
- `I18n.Apply` and the permissions dialog touch controls: UI thread.
- `StatusText` only translates exact texts (the `Known` list) and a few shapes (`Shaped`, e.g. "Paused after N steps…");
  model answers pass through untouched. Who calls it: the setter of `PilotContext.Status` (`App/PilotContext.cs`), through which
  every status line passes (`Finish`, `StopAll`, the clients' `Status` callbacks…), and the app picker error in
  `Bar/CapsuleBar.cs`. A text that can arrive by more than one path stays in the list even if one producer already translates it
  with `I18n.Tr` — that is the case of "Paused · You took control": `ActionService.WatchRequest` translates it before `Finish`, and the
  `PausedException` from `ActionContext.Check` arrives in English and is translated here. Text already in Portuguese passes
  through untouched.
- The "Registro de diagnóstico" (diagnostic log) option of the Permissions section does not turn the log on or off: it is the "Abrir pasta"
  (open folder) button (`DiagnosticLog.Folder`). The log always writes, except in the isolated tests.
