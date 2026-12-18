# Local — local commands that skip the model

Namespace `Piloto.Local`.

## What it does
Recognizes short requests (typed or spoken, pt and en) that become an action without calling the model: keyboard shortcuts,
tabs, arrows, scrolling, screen capture, clicks, recording, captions and opening apps/folders with a fixed target. It also
keeps the "a little more" follow-up after a local scroll and the Portuguese commands of the Windows previews.

## Depends on
- `Actions/Plan`, `Actions/Step`, `Actions/StepRules` — the local command formats and the grammar of local commands (`StepRules.Local`, `FromPlan`).
- `Desktop/WindowsApps`, `Desktop/Native`, `Desktop/VolumeControl` — key normalization, chord validation, volume phrases.
- `Compat/Js`, `Infrastructure/I18n` — regex and `Trim` with JS semantics; the translated folder-not-found message.

## Used by
- `Actions/ActionService`, `Actions/Act` (`Executor`) — the bar's `LocalCommands` instance: `Match`, `Completed`, `Reset`.
- `Models/ChatClient`, `Models/LocalVision`, `Models/Subscription` — recognize local commands before calling the model.
- `Actions/DesktopCommands`, `Desktop/DesktopDriver`, `Desktop/AppLauncher` — `LocalLaunches.Launches` and `OpenAllowed` to open targets.
- `Desktop/AudioMixer` — `Shortcuts.Spoken` to normalize volume phrases.
- `Bar/CapsuleBar`, `Voice/VoiceService` — `Reset` of the follow-up when stopping or switching requests.

## Files
| File | Contents |
|---|---|
| `LocalLaunches.cs` | `LocalLaunches`: shortcut and key phrases, fixed app/folder targets, `Local` (request → `Plan`), `OpenAllowed` |
| `Shortcuts.cs` | `Shortcuts` (normalization of the spoken phrase and shortcuts) and `LocalCommands` (scroll follow-up, Portuguese extras and volume) |

## Things to watch
- `LocalLaunches.Local` returns a `Plan` with the preview's Portuguese actions (`tecla`, `abrir`, `rolar`…); `LocalCommands`
  converts it to `Step` (`StepRules.FromPlan`).
- Known folders (`folder:*`) are only resolved when opening (FOLDERID_*); on failure, an error, never a guessed path.
- The Portuguese extras only apply to the preview phrases; an English form the grammar rejects stays rejected.
