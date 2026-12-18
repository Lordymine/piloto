# Handlers — one handler per desktop tool action

Namespace `Piloto.Actions.Handlers`.

## What it does
Each action a model (or a local command) can request — `click`, `drag`, `type`, `volume`… — is a class derived from
`StepHandler` (in `Actions/StepHandler.cs`). The handler declares only what differs: validation of its own fields, guard
policy (review, mutation, repetition signature, untargeted input) and running the input on the desktop. All of them are
registered once in `ActionDispatcher.Handlers`, in the order of the tool's action list.

## Hierarchy
```
StepHandler (abstract, Actions/StepHandler.cs)
├── OpenHandler          open          (OpenHandler.cs)
├── MoveHandler          move          (MoveHandler.cs)
├── ClickHandler         click         (ClickHandler.cs)
│   ├── DoubleClickHandler   double_click
│   └── RightClickHandler    right_click
├── ScrollHandler        scroll        (ScrollHandler.cs)
├── PressHandler         press         (PressHandler.cs)
├── TypeHandler          type          (TypeHandler.cs)
├── AnnotationHandler (abstract)       (AnnotationHandler.cs)
│   ├── LabelHandler         label
│   ├── BoxHandler           box
│   └── LineHandler          line
├── CopyRegionHandler    copy_region   (CopyRegionHandler.cs)
├── RecordHandler        record        (RecordHandler.cs)
├── WaitHandler          wait          (WaitHandler.cs)
├── DragHandler          drag          (DragHandler.cs)
├── WindowHandler        window        (WindowHandler.cs)
└── VolumeHandler        volume        (VolumeHandler.cs)
```

What the `StepHandler` base holds:
- **Validation** (`Validate`): fixed order — text (`RequiresText`), `ValidateBefore`, position
  (`RequiresPosition`, via `StepInput.CheckPosition`), `ValidateAfter`. Errors are `InvalidDataException` with the message
  the model sees.
- **Guard policy** read by `StepGuard`: `NeedsReview` (confirmation and reference frame), `Mutates`
  (before/after comparison and refusal of a repetition without effect), `HasScreenTarget` (target under the click, checked again
  before the pointer arrives), `Untargeted` (media keys) and `Signature` (what "the same input" is).
- **Execution**: `ChecksControlFirst` (takeover check at the start), `Prepare` (the step as it will run, before
  the sandbox admission) and `ExecuteAsync` (the input itself, with the batch's `ActionContext`). The guard before
  (`StepGuard.BeforeStep`), the sandbox admission and the status are in `ActionDispatcher.RunAsync`; the guard after and the
  result text are in `ActionContext.Settle`/`Verify` (→ `StepGuard.After`), which the handler calls at the end.

## Depends on
- `Actions` — `StepHandler`, `ActionContext`, `Step`, `StepInput`, `StepRules`, `Map.Item`, `Before`, `PausedException`.
- `Desktop` — `WindowsApps`/`WindowsApp` (open of installed apps), `VolumeControl` (Windows mixer).
- `Infrastructure` / `Compat` — `I18n` (local command results) and `Js` (`Trim` with JavaScript semantics).

## Used by
- `Actions/ActionDispatcher` — instantiates and registers all handlers; dispatches each step.
- `Actions/StepRules` — validation of each step of the batch by its action's handler.
- `Actions/StepGuard` — guard policy (`NeedsReview`, `Mutates`, `Signature`…) and `PressHandler.IsMediaKey`.
- `Actions/Executor` — `TypeHandler.Chunks` (re-exposed as `Executor.Chunks`).

## Files
| File | Contents |
|---|---|
| `AnnotationHandler.cs` | `AnnotationHandler` (abstract base) and `LabelHandler`, `BoxHandler`, `LineHandler`: marks on the overlay, without touching the desktop. |
| `ClickHandler.cs` | `ClickHandler` (left click, reviewed, target checked again) and the derived `DoubleClickHandler`, `RightClickHandler`. |
| `CopyRegionHandler.cs` | `CopyRegionHandler`: copies the capture of a region to the clipboard; reviewed. |
| `DragHandler.cs` | `DragHandler`: drag with an optional path, button always released at the end; reviewed. |
| `MoveHandler.cs` | `MoveHandler`: moves the pointer; not reviewed. |
| `OpenHandler.cs` | `OpenHandler`: opens a known program/folder or an installed app from the catalog; compares the screen afterwards. |
| `PressHandler.cs` | `PressHandler`: key shortcut; safe keys without review and media keys without a target. |
| `RecordHandler.cs` | `RecordHandler`: records the monitor for 1–15 s; in the agent, a takeover interrupts it. |
| `ScrollHandler.cs` | `ScrollHandler`: scroll of ±3000; compared afterwards. |
| `TypeHandler.cs` | `TypeHandler`: types in chunks of 60 code points, checking for a takeover; `Chunks`. |
| `VolumeHandler.cs` | `VolumeHandler`: master or per-app volume in the Windows mixer; no review and no screen comparison. |
| `WaitHandler.cs` | `WaitHandler`: waits 400 ms. |
| `WindowHandler.cs` | `WindowHandler`: focuses/maximizes/minimizes/restores/closes a window; only closing is reviewed. |

## Things to watch
- A new action, file by file:
  1. A new file in this folder (for example, ZoomHandler.cs): derived from `StepHandler` with `Action` ("zoom"), validation (`RequiresText`,
     `RequiresPosition`, `ValidateBefore`/`ValidateAfter`), guard policy (`NeedsReview`, `Mutates`,
     `HasScreenTarget`, `Untargeted`, `Signature`) and `ExecuteAsync` (the input through the `ActionContext`'s `IDesktop`).
  2. `Actions/ActionDispatcher.cs`: add the instance to `ActionDispatcher.Handlers`, at the position where the action should
     appear. **`StepRules.Actions` is not changed by hand**: it is `ActionDispatcher.Actions`, derived from that list.
  3. The JSON schema the model sees **changes separately**: add the name to the `action` `enum` (and the new fields) in
     `DesktopCommands.WindowsTool` (`Actions/DesktopCommands.cs`, as was done with `volume`); if the action is agent
     mode only, in `AgentGoal.Extend` (`Agent/Agent.cs`, like `drag` and `window`).
  4. If it is reviewed: the confirmation panel title in the `switch` of `ActionService.Review.cs` (otherwise "Pointer" appears).
  5. New input on Windows: a member in `IDesktop` (`Actions/Act.cs`) and the implementation in `Desktop/DesktopDriver.cs`.
  6. Tests: `tests/Piloto.Tests/Xunit/ActionHandlerTests.cs` (every accepted action has a handler and vice versa; the expected guard
     policy) and the table in this README.
- Handlers keep no state: one instance of each serves all batches; the batch state lives in the `ActionContext`.
- In `ActionContext.LocalOnly` (the person's own local command) there is no guard before/after and no model timing;
  the handlers test `LocalOnly` before calling `StepGuard.Recheck`.
