# Actions — bar requests, desktop tool, guard and step executor

Namespace `Piloto.Actions` (handlers in `Piloto.Actions.Handlers`, see [Handlers/README.md](Handlers/README.md)).

## What it does
Receives every bar request (typed, spoken or delegated) and takes it to the desktop: local commands, local pointer
or model (`ActionService.Work`). Defines the "desktop" tool the models call (`DesktopCommands`), validates each
batch of steps (`StepRules.Validate` + `StepInput`), runs the steps through the `Executor`/`ActionDispatcher` and protects
each step with the guard (`StepGuard`: review/confirmation, target check, before/after screen comparison).
It also handles the review panel, the annotation overlay, the takeover monitor and the Esc shortcut.

## Depends on
- `App` — `PilotService`/`PilotServices` (access to the other services: Connection, Voice, Conversation, Agent, Recording, Window).
- `Desktop` — `DesktopDriver` (implements `IDesktop`), `AppLauncher`, `WindowsApps` (app catalog), `Capture`, `VolumeControl`, `Win32`.
- `Bar` — `Visibility` (hide the bar during an action) and bar state (`Bar.CanConfirm`, status).
- `Local` — `LocalCommands` (local commands and sequences) and `LocalLaunches`.
- `Models` — `ChatCallbacks`, `ILiveClient`, `LocalServices` (request callbacks and JSON reading).
- `Agent` — `AgentService` (limits and end of the agent's goal).
- `Ui` — `Tokens`/`Fonts` (colors and fonts of the overlay and the review panel).
- `Infrastructure` / `Compat` — `I18n`, `DiagnosticLog`, `Js` (JavaScript semantics equivalents).

## Used by
- `App` (`BarWindow`, `TrayMenu`, `Program`) — `Work`, `Tick`, `StopAll`, `Track`, preferences (`ApplyPointerMode`, `ApplyConfirmActions`), `--ocr` mode (`LabelWorker.Run`).
- `Connection` (`ConnectionService`) — `BindRequest` (live client callbacks), `ArmWatch`/`DisarmWatch`, `IdleClose`.
- `Models` (`ChatClient`, `Gemini`, `LocalVision`, `RealtimeLive`) — `StepRules.Validate`, `DesktopCommands.DesktopTool`/`WindowsPrompt` and the `Act` callback.
- `Conversation`, `Voice` — `ModelFrame`, `ReviewToken`, `Work` (delegated conversation), `StopAll`.
- `Desktop` (`DesktopDriver`, `AppLauncher`) — `IDesktop`, `Annotation`, `InputGuard`.
- `Bar`, `Settings`, `Agent`, `Local` — `LabelLayout.Rounded`, `StepGuard.Confirm`, `InputGuard.Mode`, `Step`/`Plan`/`StepRules`.

## Flow of a guarded action (model step)
1. The model client (`Models/*`) receives the "desktop" tool call, validates it with `StepRules.Validate` and calls the
   `Act` callback set up in `ActionService.BindRequest`.
2. `BindRequest` (`Act` callback) → `ActionService.LogBatch` → `AgentService.AgentStep` (agent only) →
   `ActionService.Recover(ActionService.Execute(...))`.
3. `ActionService.Execute` validates the batch again (`StepRules.Validate` → `ActionDispatcher.Find` → `StepHandler.Validate`
   with `StepInput`; installed apps against the catalog) and calls `Executor.Act`.
4. `Executor.Act` (one batch at a time) → `Executor.Execute` (creates the `ActionContext`) → for each step
   `ActionDispatcher.RunAsync`:
   - `ActionContext.Check` (takeover, if `ChecksControlFirst`), status, `StepHandler.Prepare`, sandbox
     admission (`Executor.Admit`, refusal = `SandboxRefusedException`);
   - **guard before**: `StepGuard.BeforeStep` — pauses for an unchecked screen or a repetition without effect, identifies the
     control (`Map.Hit`), asks for confirmation (`ActionService.Approve` → `ReviewPanel`) when `NeedsReview` and
     `StepGuard.Confirm`, compares the target's crop (`CapturedFrame.PatchMatches`) and may activate a centered button
     through accessibility (`Before.Pressed`, then only `ActionContext.Verify`);
   - **handler**: `StepHandler.ExecuteAsync` (click and drag call `StepGuard.Recheck` right before the pointer
     reaches the target) and sends the input through `IDesktop`;
   - **guard after**: `ActionContext.Settle`/`Verify` → `StepGuard.After` (`Changed`/`Uncertain` text or the media
     key note) → `ActionContext.Append`.
5. `Executor.Act` returns `ActionContext.Result`; `ActionService.Recover` turns a recoverable `PausedException`
   or a sandbox refusal into text (`RecoveryText`/`SandboxRefusal`), which goes back to the model as the
   tool result. A non-recoverable pause propagates and the request stops (`StopAll`).

Local commands (`ActionService.Work` → `RunLocal` → `Execute(..., localOnly: true)`) go through the same executor, but
with `ActionContext.LocalOnly`: no `BeforeStep`, no `After` and no model timing.

The end of a request: the `Done` callback of `BindRequest` calls `Finish` (`ActionService.Review.cs`: puts the message in
`PilotContext.Status`, which goes through `StatusText.Localize`) and `RememberRequest` (`ActionService.cs`: keeps the request as a
quick suggestion in `recent`, via `Bar/Recent`).

## Takeover ("Pausado · Você assumiu o controle")
Moving the mouse, typing or bringing the bar to the front during a request pauses it. The rules (pointer tolerance
`pointerMode`, movement, typing) belong to `InputGuard`; three watchers apply them:
- **Request monitor** — `ActionService.WatchRequest` (`ActionService.Requests.cs`), a 45 ms timer. Armed by the
  client (`ChatCallbacks.Arm` callback), by `ActionService.ArmWatch` (`ConnectionService.AskLive` arms it at the start of
  an agent goal, counting only movement and typing) and by "point to X" (`ActionService.Steps.cs`);
  disarmed by `DisarmWatch` (via `ConnectionService.StopChat`, called by `StopAll`) and by `Finish`. When it fires:
  `ILiveClient.Interrupt`, cancels the request and calls `Finish(Tr("Paused · You took control"))`.
- **Per-step check** — `ActionContext.Check` (`ActionContext.cs`) throws `PausedException("Paused · You took control")`
  (the exception lives in `StepGuard.cs`). It is called at the start of each step by `ActionDispatcher.RunAsync` (if
  `StepHandler.ChecksControlFirst`), before each pointer frame in `ActionContext.Glide` and inside the handlers
  (`TypeHandler` at each chunk, `ClickHandler`, `DragHandler`, `ScrollHandler`, `CopyRegionHandler`).
- **Long agent step** — `TakeoverWatch` (`TakeoverWatch.cs`, through `ActionContext.Watched`): `record` and `open` of an
  agent goal, checking `ActionContext.Check` every 100 ms; it cancels the step and rethrows the pause.

The source text is English, `"Paused · You took control"`, and reaches the bar in Portuguese through both
paths: the request monitor translates it with `I18n.Tr` before calling `Finish`; the per-step check's `PausedException`
propagates with the English text and is translated by `StatusText` (the text is in the `Known` list) when it reaches
`PilotContext.Status`. The bar shows "Pausado · Você assumiu o controle" (key in `src/Piloto/Resources/i18n.pt.json`).

## Files
| File | Contents |
|---|---|
| `Act.cs` | `IDesktop` (the desktop as the executor uses it), `SandboxRefusedException`, `OpenContext` (the batch's open steps) and `Executor` (runs the validated batches). |
| `ActionContext.cs` | `ActionContext`: state of a running batch (pointer, takeover, result) handed to each handler. |
| `ActionDispatcher.cs` | `ActionDispatcher`: registry of the handlers by action name and `RunAsync` (one step: check, sandbox, guard before, handler). |
| `ActionService.cs` | `ActionService` (part 1): the request in progress (`Work`, `StopAll`), Esc, target (`Track`/`Freeze`), pointer and confirmation preferences. |
| `ActionService.Steps.cs` | `ActionService` (part 1b): the steps of a request after it takes over the bar — app catalog wait (`ResolveApp`), app to open (`Request`), local pointer (`PointLocally`), local command (`RunLocal`). |
| `ActionService.Requests.cs` | `ActionService` (part 2): live client callbacks (`BindRequest` → `BindFrames` + `BindActions`), pause recovery and takeover monitor. |
| `ActionService.Review.cs` | `ActionService` (part 3): guard, executor, `Execute`, model frames, review (`Approve`, panel) and `Finish`. |
| `Annotation.cs` | `Annotation` (Form): transparent overlay that draws label/box/line. |
| `CapturedFrame.cs` | `CapturedFrame`: captured frame identified by its JPEG data URL, with `PatchMatches` (the guard's target comparison). |
| `DesktopCommands.cs` | `DesktopCommands`: the models' "desktop" tool, the Windows prompt and the conversion to legacy plans. |
| `InputGuard.cs` | `InputGuard`: pointer tolerance, movement watcher, alignment and typing detection. |
| `LabelLayout.cs` | `LabelLayout`: position and drawing of the label; `Rounded` also used by the bar. |
| `LabelWorker.cs` | `LabelWorker`: OCR process (`--ocr`, Tesseract) that reads words from the screen. |
| `Map.cs` | `Map`: accessibility map (`Box`, `Entry`, `Item`, `Query`), `Hit`, `Hints`, `PointTarget`, `Find`. |
| `Plan.cs` | `Plan`: legacy Portuguese step ("abrir", "clicar"…) still used by the review and the local commands. |
| `PointerTolerance.cs` | `PointerTolerance`: loads/saves the pointer tolerance (preferences.json, migrates pointer.txt). |
| `Pointing.cs` | `Pointing`: OCR via `Piloto.exe --ocr` to find a label on the screen in 0–1000. |
| `Review.cs` | `Review` (part 1): reference crop of a reviewed step, `Capture` and `Matches`. |
| `ReviewPanel.cs` | `ReviewPanel` (Form): confirmation card with `Answer`, Ctrl+Shift+Enter and `Place` (never covers the target). |
| `ReviewPicture.cs` | `Review` (part 2): `Marker` and `Picture`, the image shown in the review panel. |
| `Step.cs` | `Step` (a tool step, 0–1000) and `StepRules` (batch validation, app/shortcut catalog, local commands, `FromPlan`/`ToPlan`). |
| `StepGuard.cs` | `StepGuard`: `BeforeStep`, `Recheck`, `After`, `Observe`, `Point`; plus `ControlAccess`, `IControlAdapter`, `Snapshot`, `PausedException`, `Approval`, `Before`. |
| `StepHandler.cs` | `StepHandler`: abstract base of the handlers (validation, guard policy, execution). |
| `StepInput.cs` | `OpenCatalog` (catalog view per batch) and `StepInput` (raw fields under validation, `CheckPosition`/`CheckRegion`, `Build`). |
| `TakeoverWatch.cs` | `TakeoverWatch`: runs a long agent step (record, open) checking for a takeover every 100 ms. |

## Things to watch
- The English texts returned to the model ("Paused · …", "No visible change…", "Invalid position"…)
  are part of the contract with the models: do not translate them.
- Each action's policy (review, mutation, repetition signature, untargeted input) lives in the handler, not in the guard;
  a new action = a new handler registered in `ActionDispatcher.Handlers` (see Handlers/README.md). `StepRules.Actions` is
  derived from that list (`ActionDispatcher.Actions`): it is not edited; the tool schema (`DesktopCommands.WindowsTool`)
  is.
- `StepGuard.Confirm` only turns off the confirmation request; the reference frame, the crop comparison and the
  check afterwards stay the same.
- One batch at a time: `Executor.Act` refuses another while a batch is running or an approval is pending. Everything runs async on the
  UI thread; screen captures and the mixer go to `Task.Run`.
- `Plan` and the `FromPlan`/`ToPlan` conversions are legacy (Portuguese local commands) and still feed the
  review panel.
