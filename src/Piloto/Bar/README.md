# Bar — the bar's capsule and its visual components

Namespace `Piloto.Bar`.

## What it does
Draws the Piloto bar as a capsule that changes shape with the state (Ready, Listening, Working, Done): request field, model line, agent plan, Markdown answer, suggestion chips, shadow and animations.
It only **reads** the services' state (through `BarWindow.Services` and `PilotContext`) and calls their entry points (`ActionService.Work`, `StopAll`, `VoiceService.Listen`…); no business rule lives here.
It also holds the visual theme (`BarStyle`: colours, symbol, drawn buttons, window frames) used by the whole app, and the window's position/visibility logic (`BarBounds`, `Visibility`).

## Depends on
- `App/BarWindow`, `App/PilotContext`, `App/BarControls` — the window that owns the capsule, the shared state and the mirrored controls.
- `Actions/ActionService`, `Voice/VoiceService`, `Connection/ConnectionService`, `Agent/AgentService`, `Conversation/ConversationService` — state read on every update and actions triggered by the buttons.
- `Ui` (`Tokens`, `Fonts`, `PillButton`, `PlainLabel`, `LabelLayout`) — colour tokens, fonts and base controls.
- `Infrastructure` (`I18n`, `Languages`, `StatusText`), `Compat/Js`, `Desktop/WindowsApps`, `Settings/SettingsWindow.ProviderNames` — texts, languages, the "Apps" picker and the provider names.

## Used by
- `App/BarWindow` — creates the `CapsuleBar`, uses `BarStyle` and `Visibility`/`IBarWindow`.
- `Settings`, `Ui`, `Connection`, `Actions`, `Infrastructure` — use `BarStyle` (theme, `Rounded`, `Dress`, `Panel`, `Frame`) in windows and dialogs.
- `Actions` — uses `Visibility` (parking the bar) and `Recent` (recent requests).
- Tests — `MarkdownView.Opener`, `BarShadow.Render`, `CapsuleBar.BarShapes`, `BarStyle.Forced`.

## Files
| File | What it has |
|---|---|
| `CapsuleBar.cs` | `CapsuleBar` (partial): the capsule's shared state, the components, the shortcuts to the services and `BarState`. |
| `CapsuleBar.Layout.cs` | `CapsuleBar` (partial): window events, `SizeBar` and `UpdateBar` (layout per state, on every change and every 120 ms). |
| `CapsuleCanvas.cs` | `CapsuleCanvas`: painted parts (border, waves, live dot, progress ring and bar, Done badge) and the 30 fps motion. |
| `CapsuleFrame.cs` | `CapsuleFrame`: position, region (capsule ∪ chips), dragging and the window's shadow layer. |
| `BarShadow.cs` | `BarShadow`: a click-through layered window with shadow, glow and anti-aliased corners. |
| `BarBounds.cs` | `BarBounds`: computes the bar's position (horizontal centre and top, inside the work area). |
| `BarInput.cs` | `BarInput`: the capsule's request field mirrored into the panel's, `Send`, hint and RTL direction. |
| `BarStatus.cs` | `BarStatus`: dot, model line and the state on the right; the panel's model · voice · destination line. |
| `MicButton.cs` | `MicButton`: the main button (send / listen / stop; hold 0.6 s = live conversation). |
| `SuggestionStrip.cs` | `SuggestionStrip`: the quick suggestion chips under the capsule. |
| `Recent.cs` | `Recent`: reads and updates the "recent" list in preferences.json (last three requests). |
| `PlanView.cs` | `PlanView`: the agent's plan, one row per step with its status mark. |
| `Markdown.cs` | `Markdown`: parser of the replies' Markdown subset (`Parse`, `Inline`, `Plain`, `SafeLink`). |
| `MarkdownView.cs` | `MarkdownView`: lays out and paints the formatted answer; http(s) links only, opened by a click. |
| `BarStyle.cs` | `BarStyle` (partial): colours, the Piloto symbol, `Rounded`, `Option`, `Entry`, `Glyph` and `IconButton`. |
| `BarStyle.Theme.cs` | `BarStyle` (partial): theme preference, `Changed`, `EffectiveDark`, `ReduceMotion` and dressing windows/controls. |
| `Visibility.cs` | `IBarWindow` and `Visibility`: parking/restoring the bar during actions and watching the active window. |

## Things to watch
- The components hold no rules: the state (`BarState`) is derived in `CapsuleBar.UpdateBar` (`CapsuleBar.Layout.cs`), in this order of priority:
  1. **Working** if `Connection.Busy`, or a request is running (`Actions.Source`), or waiting for the app catalog (`Actions.CatalogWait`), or a proposal is waiting for confirmation (`Actions.Proposal`);
  2. otherwise **Listening** if `Voice.Listening`;
  3. otherwise **Done** if there is a visible answer (status not empty, not dismissed), it is the text marked by `MarkDone` (called by `ActionService.RememberRequest` at the end of the request, through `IPilotWindow.MarkDone`) and the user did not click "Continue from here";
  4. otherwise **Ready**.
  "Done" has no timeout: it lasts until the status changes (another text), the dismiss button (×) or "Continue from here". `UpdateBar` runs on every change and on the 120 ms refresh.
- The answer shown is the status text itself (`Widgets.Status.Text`); changing the status brings the answer back (`dismiss = false`).
- The capsule field mirrors `Widgets.Input`, which is what `ActionService.Work` reads (`BarModel.Request`).
- Enter is not handled as a key: it is the window's `AcceptButton`, swapped by `SizeBar` — in the capsule, the `MicButton` (with text, `MicButton.Clicked` → `BarInput.Send` → `ActionService.Work(false)`); in the full panel, the "Send request" button (`BarControls.Ask`), whose click `BarWindow.WireCapsule` wires to `Work(false)`. Only Esc has a handler (`Owner.KeyDown` in `CapsuleBar.Wire`).
- Colours: everything the bar paints comes from `Tokens` (`Ui/Theme.cs`) through `BarStyle.T`. Outside the table there are only opacities over token colours (the pulse and the highlight in `CapsuleCanvas.cs`, the danger button highlight in `BarStyle.cs`) and, in `BarStyle.Theme.cs`, `NoteGray` and `Color.Firebrick`, which **are not painted**: they serve to recognize old labels and swap them for the theme's `Muted`/`Danger`. Changing a colour means changing `Tokens`.
- `BarStyle` is used outside the bar (Settings, dialogs, `Ui`): changes here affect the whole app.
- Model text is never interpreted: `PlanView` draws titles as plain text and `MarkdownView` only opens http(s) links after a click.
- `Visibility.WatchActiveWindow` runs the callback on the timer thread (pool), not on the UI thread.
