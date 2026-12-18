# Changelog

All notable changes to Piloto are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/)
and versions follow [Semantic Versioning](https://semver.org/spec/v2.0.0.html). While the version is 0.x, any release
may change behavior.

The version lives in `Directory.Build.props` (`<Version>`) and the app reads it from the assembly at runtime. Changes not
yet released go under **[Unreleased]**.

## [Unreleased]

## [0.0.1-alpha] - 2026-12-17

First public release. It is an **alpha**: it works for its developer's everyday use, but it still has rough edges, and
the installer is not signed (Windows SmartScreen may warn on first run).

### What Piloto does
- **Bar and tray.** A capsule-shaped bar at the top of the screen (Ready, Listening, Working, Done), shown and hidden
  with **Ctrl + Space** (or Alt + Space) and from the tray icon. One instance per user.
- **An agent that operates your PC.** You ask by text or voice and Piloto clicks, drags, types, uses shortcuts, opens
  any installed app by name, scrolls, focuses, maximizes, minimizes and closes windows, annotates and records the
  screen. It sees the screen through screenshots and Windows accessibility (UI Automation).
- **Agent mode.** For multi-step goals: it shows a short plan in the bar, carries it out, checks the result of each step
  and keeps going until it is done, within step and minute limits. Esc, Stop, moving the mouse or typing interrupt it.
- **Action guard.** Before each step the guard checks that the target is still the same; clicks, typing and keys
  outside the safe list ask for confirmation on a review card (confirmation can be turned off). An action with no
  visible effect is not blindly repeated; administrator windows get a warning.
- **Connections.** ChatGPT via Codex (your ChatGPT account), OpenAI Realtime, Gemini Live (Google or OpenRouter),
  OpenRouter, Vercel AI Gateway, any OpenAI-compatible API and local models (Ollama, MonstarX Studio, MiniCPM).
  "Help me choose" suggests a connection.
- **Voice.** The microphone goes straight to the connection when it understands audio (Realtime, Gemini Live). For the
  others, speech is transcribed by **local Whisper** (no audio sent; the model is not in the installer, see the README),
  by **Groq** or by **Google Gemini** (Gemini Transcribe), with automatic fallback between them when one hits its limit,
  and a filter that does not send short or noise-only clips. Optional "Piloto" wake word; a speech detector that adapts
  to background noise.
- **Live conversation** (optional, off by default). Gemini Live talks by voice, sees the screen and performs simple
  actions; it delegates complex requests to the GPT agent (ChatGPT via Codex) and reports progress out loud. You can
  interrupt by speaking, and "stop" cancels the agent.
- **Volume and media.** Master volume and per-app volume, as in the Volume Mixer ("set Chrome volume to 20", "mute
  Spotify"), and media keys (play/pause, next, previous). Simple phrases run locally, with no model.
- **Local commands.** "Open the calculator", "scroll down", "a little more", "volume 30" work even without a configured
  connection, without calling any model.
- **Settings.** A window with Connection, Agent, Voice, Permissions and General. The connection is saved with a button;
  everything else applies immediately. Screen and microphone test without sending anything.
- **Interface.** Portuguese (Brazil), with English, Korean and Chinese; Windows light and dark themes; embedded Inter,
  Space Grotesk and JetBrains Mono fonts; formatted text in replies; keyboard and screen reader support.
- **Privacy.** Preferences in `%LOCALAPPDATA%\SkydiveWindows`; API keys encrypted with Windows DPAPI; a local
  diagnostic log that never records keys, model responses or speech, deleted after 7 days.
- **Installer and updates.** A setup (Velopack) that installs into your profile, without administrator rights, with
  shortcuts in the Start menu and on the Desktop. The installed app checks GitHub releases for new versions, including
  pre-releases; it only downloads and restarts when you ask (Check for Updates, in the tray or in Settings › General).

[Unreleased]: https://github.com/Lordymine/piloto/compare/v0.0.1-alpha...HEAD
[0.0.1-alpha]: https://github.com/Lordymine/piloto/releases/tag/v0.0.1-alpha
