<div align="center">

<img src="docs/images/logo.png" alt="Piloto logo" width="96" height="96">

# Piloto

### Say what you want. Piloto does it on your PC.

A Windows agent that sees your screen, understands your request, by voice or text, and gets it done: clicks, keyboard,
windows, apps and volume. It asks before anything that matters, and you can stop it with Esc.

[![Release](https://img.shields.io/github/v/release/Lordymine/piloto?include_prereleases&label=release&color=1fb8a5)](https://github.com/Lordymine/piloto/releases)
[![MIT License](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
[![Quality](https://github.com/Lordymine/piloto/actions/workflows/quality.yml/badge.svg?branch=master)](https://github.com/Lordymine/piloto/actions/workflows/quality.yml)
[![Windows 10 | 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows&logoColor=white)](#install-in-3-steps)

<a href="https://github.com/Lordymine/piloto/releases"><img src="https://img.shields.io/badge/Download_Piloto-Windows_x64-1fb8a5?style=for-the-badge&logo=windows&logoColor=white" alt="Download Piloto for Windows" height="44"></a>

<br><br>

<img src="docs/images/hero.png" alt="The Piloto bar in dark and light themes: ready, listening, working through a plan and done" width="880">

</div>

> [!WARNING]
> **Alpha release (0.0.1-alpha).** It works for everyday use, but it still has rough edges and the installer is not
> signed. Piloto really operates your PC: keep action confirmation turned on until you know it well.

> [!NOTE]
> The app's interface is available in Portuguese (Brazil), English, Korean and Chinese.

---

## Why Piloto?

A lot of computer time goes into small, repetitive tasks: opening the same program, arranging windows, hunting for a
button, adjusting an app's volume, copying something from one place to another. Piloto does that for you.

- **Save time:** describe the goal ("open Paint and draw a house", "put the windows side by side") and it plans the
  steps, carries them out and checks each one until it is done.
- **Accessibility:** you can operate the computer **with your voice alone**, even in apps that were never designed for
  it, because Piloto sees the screen and uses Windows accessibility to find the controls.
- **Safety first:** before each step it checks that the target is still the same; anything that changes something asks
  for your confirmation. Press Esc to stop a task.

## What it does

Piloto can [draw over open apps](docs/desenhos-desktop.md). Try “Jogo da velha”, “Escreva na tela: reunião às 15h” or “Aponte para Salvar”. Click the X to dismiss one drawing, drag it by the X to reposition it, or press Esc to clear the boards when idle. The independent pointer is the default for new users and previous Standard users. Apps that require physical input may ignore virtual clicks. For visible standard Windows Edit fields, coordinate-based `set_value` replaces the field contents and `append_text` adds text at the end of a background field. Both use direct input without a global paste. A single model click places a private caret in a compatible background Edit or in a separate native Edit while you type in another standard text box in the same window. The agent can type, paste, navigate with arrows, Home, End and Ctrl+Home/End, select with Shift or Ctrl+A and delete with Backspace or Delete. When you switch away from a native Edit after the agent clicks it, the next step can continue privately at the verified selection in the same request. Moving focus into the agent’s field blocks a pending private edit. Run [DemonstrarCursor.cmd](DemonstrarCursor.cmd) to preview the black agent cursor without sending any input. Global typing, pasting and shortcuts still share the keyboard. Independent mode checks the foreground window, focused native control, thread and process before sending each chunk or shortcut.

The agent's isolated Chrome or Edge page supports private mouse clicks and text insertion. The `browser` action accepts `{"click":"#city","insert":"São José"}` on the open page or `{"click":"button.confirm"}` for a click alone. Use one unique CSS selector. Text goes at the clicked caret. This session uses a temporary profile and cannot operate your existing signed-in tabs.

<table>
<tr>
<td width="50%" valign="top">

**Ready for your request.** A discreet bar at the top of the screen, opened with **Ctrl + Space**. Type or speak; the
suggestions bring back your recent requests.

<img src="docs/images/bar-ready-light.png" alt="Bar ready, light theme" width="100%">

</td>
<td width="50%" valign="top">

**Listening.** Speak naturally; a pause sends. The wake word "Piloto" is optional.

<img src="docs/images/bar-listening-dark.png" alt="Bar listening, dark theme" width="100%">

</td>
</tr>
<tr>
<td width="50%" valign="top">

**Working through a plan.** In agent mode, Piloto shows the steps, the progress and the elapsed time. **Esc** stops
everything.

<img src="docs/images/bar-working-dark.png" alt="Bar working through the plan, dark theme" width="100%">

</td>
<td width="50%" valign="top">

**Done.** A formatted summary of what was done, and an invitation to pick up from there.

<img src="docs/images/bar-done-light.png" alt="Bar with the request done, light theme" width="100%">

</td>
</tr>
<tr>
<td width="50%" valign="top">

**Action confirmation.** Typing, clicking, reading local files and keys outside the safe list ask for an "Allow once".

<img src="docs/images/confirmation-dark.png" alt="Action confirmation card, dark theme" width="100%">

</td>
<td width="50%" valign="top">

**Live conversation.** Gemini Live talks with you and hands the bigger tasks to the GPT agent, which works in plain
sight.

<img src="docs/images/bar-live-agent-dark.png" alt="Live conversation with the agent at work" width="100%">

</td>
</tr>
</table>

## Features

| | Feature | What you can do |
|---|---|---|
| 🧭 | **An agent that operates your PC** | Click, drag, type, use shortcuts, open any installed app by name, scroll, focus, maximize, minimize and close windows, mark up the screen and record it. In agent mode it plans and keeps going on its own until it is done, within step and time limits. |
| 🎙️ | **Real-time voice** | With **Gemini Live** (or OpenAI Realtime), the microphone goes straight to the model, which listens, sees the screen and acts. |
| 💬 | **Live conversation with GPT behind it** | Gemini Live talks by voice and delegates complex requests to the GPT agent (ChatGPT via Codex), reporting progress as it goes. Interrupt by speaking; "stop" cancels. |
| 📝 | **Cloud or local transcription** | **Groq** (Whisper Large V3) or **Google Gemini** in the cloud, with automatic fallback between the two; or **local Whisper**, so audio never leaves your computer. |
| 🔊 | **Per-app volume and media keys** | "Set Chrome volume to 20", "mute Spotify", play/pause, next track. Simple phrases run locally, with no model. |
| 🛡️ | **Action guard** | Checks the target before each step, asks for confirmation on anything that changes something, never blindly repeats an action that had no effect, and stops on Esc. |
| 🌗 | **Light and dark themes** | Follows the Windows theme or your choice, with its own fonts and support for keyboard and screen readers. |
| 🔐 | **Privacy** | API keys encrypted by Windows (DPAPI), a local log with no keys, responses or speech, and nothing sent without a configured connection. |

**Available connections:** ChatGPT via Codex (your ChatGPT subscription, no key needed), OpenAI Realtime, Gemini Live
(Google or OpenRouter), OpenRouter, Vercel AI Gateway, any OpenAI-compatible API, and local models (Ollama, MonstarX
Studio, MiniCPM).

<details>
<summary><b>See the Settings</b></summary>
<br>

| Connection | Voice |
|---|---|
| <img src="docs/images/settings-connection-dark.png" alt="Settings, Connection, dark theme"> | <img src="docs/images/settings-voice-light.png" alt="Settings, Voice, with the live conversation, light theme"> |

| Agent | Permissions and privacy |
|---|---|
| <img src="docs/images/settings-agent-light.png" alt="Settings, Agent, light theme"> | <img src="docs/images/settings-permissions-dark.png" alt="Settings, Permissions and privacy, dark theme"> |

</details>

## How it works

```mermaid
flowchart LR
    You["You<br/>voice or text"] --> Bar["Piloto bar"]
    Bar --> Local{"Simple<br/>command?"}
    Local -- yes --> Actions
    Local -- no --> Model["Chosen model<br/>GPT · Gemini · local"]
    Screen["Screen<br/>capture + accessibility"] --> Model
    Model --> Guard["Action guard<br/>checks the target and asks for confirmation"]
    Guard --> Actions["Windows actions<br/>mouse · keyboard · windows · volume"]
    Actions --> Screen
```

1. You ask through the bar, by text or voice. Simple phrases ("open the calculator", "scroll down", "volume 30") run
   right on the computer, without calling any model.
2. For everything else, the chosen model receives the request and, when needed, an image of the screen and the names of
   the controls in the active window (if you allow it).
3. The response becomes steps. The guard checks each one, asks for confirmation when the action changes something, and
   stops if you take control.
4. After acting, Piloto looks at the screen again to check the result and decide the next step.

## Install in 3 steps

Requirements: **Windows 10 or 11, x64**. The current version runs on Windows only (macOS and Linux are on the
[roadmap](#roadmap)). The installer already includes .NET.

1. **Download** `Piloto-win-Setup.exe` from the latest version on
   [Releases](https://github.com/Lordymine/piloto/releases) (alpha versions show up as *pre-release*).
2. **Run it.** It installs for your user only, without asking for administrator rights, with shortcuts in the Start
   menu and on the Desktop. Since the installer is not signed yet, SmartScreen may warn you: click **More info → Run
   anyway**.
3. **Open Piloto** from the shortcut. To update, use *Check for Updates…* in the tray or in Settings › General: it only
   downloads and restarts when you ask.

**Optional:** the [Codex CLI](https://github.com/openai/codex) signed in to your account, to use ChatGPT; the local
Whisper model (`ggml-base.bin` from [whisper.cpp](https://huggingface.co/ggerganov/whisper.cpp/tree/main), saved as
`%LOCALAPPDATA%\SkydiveWindows\models\base.bin`), for voice without the cloud; and FFmpeg on your `PATH`, to record the
screen.

<details>
<summary><b>Run from source</b></summary>
<br>

Requirements: Windows 10 or 11 (x64) and the [.NET 10 SDK](https://dotnet.microsoft.com/download) (version in
`global.json`).

```powershell
git clone https://github.com/Lordymine/piloto.git
cd piloto
pwsh -NoProfile -File tools/Get-Tessdata.ps1     # OCR model (optional, for pointing at text on screen)
dotnet build src/Piloto/Piloto.csproj -c Release
.\Start.cmd
```

`Start.cmd` opens `bin\Release\net10.0-windows\Piloto.exe`. When run from source, the app does not update itself:
updates only exist in the installed version. Details in [`CONTRIBUTING.md`](CONTRIBUTING.md).

</details>

## First run

1. The bar appears at the top of the screen. **Ctrl + Space** (or Alt + Space, if that one is taken) shows or hides
   the bar; the tray icon also brings it back.
2. On the welcome screen, open **Settings → Connection** and choose the model. If in doubt, **Help me choose** suggests
   a connection. Enter the key, if there is one, and save the connection.
3. Under **Permissions**, test the screen and the microphone (nothing is sent during this test).
4. Type a request and press **Enter**, or use the microphone. **Esc** stops the request; pressing Esc twice in a row
   stops and hides the bar. **Ctrl + Alt + D** dictates: what you say is typed into the app in front until you press
   it again (it needs a transcriber; say "vírgula", "ponto final" or "nova linha" for punctuation).

Try: *"open the calculator"*, *"put the windows side by side"*, *"set Spotify volume to 20"*, *"what's on this
screen?"*, *"open Paint and draw a house"*.

### Pausing a typed agent task

During a typed agent request, enter `pausar tarefa roteiro` in the bar. Use `listar tarefas`,
`retomar tarefa roteiro` or `esquecer tarefa roteiro`. Up to 16 named requests and their plans can be
saved locally under your Windows account with DPAPI. Starting Piloto never runs them automatically.
Resuming starts a fresh client with new step and time limits on the original provider. The model must
recheck the screen because the plan may be outdated. A reported completion removes the saved copy.

## Privacy and security

- **Your data stays on your computer**, in `%LOCALAPPDATA%\SkydiveWindows`: `preferences.json` (connection,
  preferences and keys), `apps.txt` (the `.exe` files you added) and `logs\` (diagnostic log, deleted after 7 days).
  Updating or uninstalling the app does not delete this folder. Screen recordings go to your Videos folder.
- **API keys** are encrypted with **Windows DPAPI**, scoped to your user; without DPAPI, the key is not saved.
  Environment variables (`OPENAI_API_KEY`, `GEMINI_API_KEY`, `GROQ_API_KEY`, `OPENROUTER_API_KEY`,
  `AI_GATEWAY_API_KEY`, `PILOTO_CUSTOM_API_KEY` with `PILOTO_CUSTOM_BASE_URL`) take priority over the saved key.
- **The log never records** keys, model responses, transcribed speech or the text the agent types.
- **What goes to the cloud:** the chosen provider receives the request and, when it needs to see the screen, images of
  the main monitor. Live voice connections receive continuous audio and up to one image per second while listening.
  Control names are only sent if you allow it, and audio and images are paused during a confirmation.
- **Google Gemini free tier:** on free quotas, Google may use what is sent to improve its products. Use a paid key or
  another provider if that is not acceptable.
- **Administrator windows** (such as Task Manager) are protected by Windows, and Piloto tells you when it cannot
  control them. Actions already carried out are not undone automatically, and external services may charge you.

Found a security flaw? Follow the [security policy](SECURITY.md) and report it privately.

## FAQ

<details>
<summary><b>Do I have to pay for anything?</b></summary>

Piloto is free and open source. The models are yours to choose: you can use your ChatGPT subscription (via Codex),
provider keys (some have a free tier, such as Google Gemini and Groq) or local models, with no cloud cost.
</details>

<details>
<summary><b>Does it work offline?</b></summary>

Local commands (opening apps, scrolling, volume, media keys) always work. With local Whisper and a local model
(Ollama, MonstarX Studio or MiniCPM), nothing leaves the machine.
</details>

<details>
<summary><b>Can Piloto do something I don't want?</b></summary>

By default, clicks, typing, reading local files and keys outside the safe list ask for confirmation. The guard checks the target before each
step. Esc stops the task. Moving the mouse stops it only in shared pointer modes. It also asks before sending, buying or deleting
anything when it needs you. Even so, this is an alpha: keep an eye on what it does.
</details>

<details>
<summary><b>Does it work on Mac/Linux?</b></summary>

Not yet: the current version runs on Windows 10/11 x64 only. macOS and Linux support is on the [roadmap](#roadmap),
with no date: macOS first, then Linux (starting with X11; on Wayland the agent will have fewer capabilities).
</details>

<details>
<summary><b>Why does Windows warn me when installing?</b></summary>

The installer does not have a code signature yet, so SmartScreen shows a warning. Always download from this
repository's [Releases](https://github.com/Lordymine/piloto/releases) page.
</details>

<details>
<summary><b>Which languages can I speak to it in?</b></summary>

The interface is available in Portuguese (Brazil), English, Korean and Chinese. Local commands understand Portuguese
and English, and the models understand requests in most languages; replies follow the language of the request or the
one you choose.
</details>

<details>
<summary><b>How do I uninstall it?</b></summary>

Windows Settings › Apps › Installed apps › Piloto › Uninstall. To also delete the preferences and keys, remove the
`%LOCALAPPDATA%\SkydiveWindows` folder.
</details>

## Roadmap

Piloto is in **alpha**. Next up:

- [ ] Signed installer (no SmartScreen warning)
- [ ] More local commands in Portuguese, with no model
- [ ] Configurable wake word
- [ ] More real-time voice providers
- [ ] Step-by-step guide to local models
- [ ] **macOS and Linux support** (no date): split a cross-platform core from the Windows-only part and move the
  interface to Avalonia. macOS first; then Linux, starting with X11 (on Wayland the system limits mouse and keyboard
  control, so the agent will have fewer capabilities there).

Ideas and priorities are discussed in the [issues](https://github.com/Lordymine/piloto/issues).

## Contributing

Contributions are very welcome: code, tests, documentation, translations and usage reports.

- [Contributing guide](CONTRIBUTING.md): environment, build, tests, style, commits and CI
- [Opening an issue](docs/opening-an-issue.md) and [opening a pull request](docs/opening-a-pull-request.md)
- [Architecture](docs/architecture.md) and [testing](docs/testing.md)
- [Governance](docs/governance.md), [security](SECURITY.md) and [Code of Conduct](CODE_OF_CONDUCT.md)
- [Changelog](CHANGELOG.md)

## License

Distributed under the **MIT** license: see [`LICENSE`](LICENSE).

Third-party notices: [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).
