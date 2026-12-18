# Desktop — Piloto's arm in Windows: screen, mouse, keyboard, windows, apps and volume

Namespace `Piloto.Desktop`.

## What it does
Everything that really touches Windows lives here. It captures the primary screen and prepares the images for the models,
moves and clicks the mouse, types and presses shortcuts (SendInput), maximizes, minimizes, focuses and closes other apps'
windows, reads the catalog of installed apps and opens them, changes the volume in the Windows mixer, records the screen as
WebM and reads the controls of the active window through UI Automation in a helper process (`Piloto --uia`). Nothing here
decides what to do: `Actions` decides (executor, guard, validation). This folder only executes.

## Depends on
- `Actions` — `ActionService` (owner of `AppLauncher`/`DesktopDriver`), `IDesktop`, `Step`/`Plan`, `OpenContext`, `InputGuard`,
  `StepRules`, `IControlAdapter`/`Map`/`Snapshot`, `Annotation` (the marks on screen)
- `App` — `PilotContext` (status, translation, config) and `PilotService` (base of `RecordingService`)
- `Compat` — `Js` (text normalization and regex)
- `Local` — `LocalLaunches` (legacy "open" destinations) and `Shortcuts` (spoken volume phrases)
- `Infrastructure` — `I18n` (app catalog error messages and the UI texts of this folder)
- `Models` — `HelperEnvironment` (FFmpeg's minimal environment) and `LocalServices.Text`
- NAudio (Core Audio), UI Automation (`System.Windows.Automation`), user32/kernel32/advapi32/shcore through P/Invoke

## Used by
- `Actions` — executor and handlers: capture, app catalog, volume, keyboard, pointer position, request target
- `App` — `Program` (`--uia` mode → `UiaWorker.Run`), `BarWindow` (capture, `WindowsControls.Shield`, `Win32`), `TrayMenu`
- `Bar` — `CapsuleBar` (app catalog for suggestions and the picker)
- `Local` — `Shortcuts` (`VolumeControl.Phrase`) and `LocalLaunches` (`Native.IsChord`)
- `Models` — `Gemini` (capture, keyboard and app catalog)
- `Settings` — `PermissionsSection` (test screen capture)

## Files
| File | What it holds |
|---|---|
| `AppLauncher.cs` | `AppLauncher`: app picker (`ChooseApp`), resolution of "open" and launching of installed apps |
| `AppPicker.cs` | `AppPicker`: the app picker dialog (search, list and "Add .exe…"), opened by `AppLauncher.ChooseApp` |
| `AudioMixer.cs` | `AudioSession`, `IAudioMixer`, `CoreAudioMixer` (Core Audio) and `VolumeControl` (volume action and Portuguese phrases) |
| `Capture.cs` | `Capture`: capture of the primary screen with the pointer, downscaling to 1440 px and JPEG 78 for the models |
| `DesktopDriver.cs` | `DesktopDriver`: the executor's `IDesktop` driver (pointer, keyboard, marks, crops, recording, window commands) |
| `DesktopWindows.cs` | `DesktopWindows`: other apps' windows in z-order, process name and bringing to the front |
| `Destination.cs` | `Destination`: the other app's window that is the request's target, and recognizing the bar |
| `Native.cs` | `Native`: keyboard through SendInput (shortcuts, Unicode text, prepared strokes) |
| `PointerPosition.cs` | `PointerPosition`: conversion from physical px to logical ones (DIPs) per monitor |
| `RecordingService.cs` | `RecordingService`: screen recording as WebM (`Record` → `Encode` → `WriteFrames` → `Publish`, FFmpeg) and region crop/copy as PNG |
| `UiaWorker.cs` | `UiaWorker`: the `--uia` helper process that reads controls and invokes buttons through UI Automation |
| `Win32.cs` | `Win32`: shared P/Invoke declarations (user32, kernel32, advapi32, shcore) and window utilities |
| `WindowsApps.cs` | `WindowsApp` and `WindowsApps`: catalog of installed apps (snapshots, wait budget, resolution, `Start`) |
| `WindowsApps.Catalog.cs` | Part of `WindowsApps` that reads the catalog sources (`Gather`): shell:AppsFolder, App Paths, shortcuts, processes and `apps.txt` |
| `WindowsControls.cs` | `WindowsControls` (`IControlAdapter`; each query is an `Exchange` with the helper), `HelperCommand`, `IHelperChild`, `ProcessChild`: client of the UIA helper |

## Points of attention
- Real effects: `Native`, `DesktopDriver`, `DesktopWindows`, `VolumeControl.Apply` and `WindowsApps.Start` touch the keyboard,
  the mouse, the windows, the mixer and open programs. Tests use the swap points (`Native.Recorder`, `VolumeControl.Create`,
  `WindowsControls(start)`), never the real desktop.
- Mouse and keyboard, method by method (`DesktopDriver`, explicit implementation of `IDesktop`): `Move` → `SetCursorPos`
  (Win32; a failure on an elevated window becomes a notice); `Click` and `Button` → `mouse_event` (button where the pointer is,
  already aligned); `Scroll` → wheel `mouse_event`; `Drag` → absolute `mouse_event` (`MOUSEEVENTF_MOVE | ABSOLUTE`, so Paint
  receives the stroke) and a corrective `SetCursorPos`; keyboard (`Press`, `Type`) → `SendInput` in `Native`. Called by:
  `ActionContext.Glide`/`MoveTo` (one jump, or 16 frames with "slower mouse") and the handlers in `Actions/Handlers`.
- Coordinates: everything in physical px of the primary screen; `PointerPosition` converts to logical ones (DIPs) when needed.
- Elevated windows (Task Manager etc.) refuse input (UIPI): the driver says so instead of failing silently.
- Disk: only `WindowsApps.Remember` writes (`%LOCALAPPDATA%\SkydiveWindows\apps.txt`) and `RecordingService` writes to Videos
  (`Piloto-<ms>.webm`); FFmpeg's temporary file in `%TEMP%` is deleted.
- The UIA helper runs with a minimal environment (no API keys) and is killed after 1850 ms; it never reads password boxes or values.
- The app catalog is loaded on a background STA thread and is valid for 60 s; the maximum wait per request is 30 s (`Budget`).
