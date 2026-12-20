# Porting Skydive (ChatGPT for Windows) ideas into Piloto

Skydive is the internal name of OpenAI's ChatGPT/Codex desktop app for Windows (an Electron
shell over a native WinUI layer and the Codex engine). It was studied statically, without
running it: the package was inventoried and the JavaScript bundles were parsed by REA. No code
was copied; what follows is a ledger of the ideas that were reimplemented in C# and of the
ones that were deliberately left out.

## What was ported

| Skydive capability | Piloto implementation |
| --- | --- |
| Persistent memory of the user | `Infrastructure/Memory.cs`: facts in `memory.json`, ranked by the request (whole words, accents ignored), injected with a budget; the `remember`/`forget` actions and the Settings card |
| Memory of the conversation | `Infrastructure/ConversationLog.cs`: the last exchanges in `conversation.json`, injected as a recap and readable by a local command |
| Skills (markdown instructions) | `Infrastructure/Skills.cs`: user files from the skills folder, budgeted into the prompt |
| Prompt assembly | `Models/ChatCallbacks.cs` (`PromptContext` = preferences + memory + skills + recap) reaches every client, including the local ones |
| Computer use / pointing | The single `desktop` tool with 0-1000 coordinates, the accessibility map, target rechecking and the takeover watch (`Actions/StepGuard.cs`, `Desktop/`) |
| Readable window text | In agent mode the UIA helper also reads the focused control, the selected text and the document text (TextPattern), bounded and never from a password control (`Desktop/UiaWorker.cs`); `Map.WindowText` adds them to the agent's hints |
| Browser use | The `browser` action drives a hidden Chrome/Edge over the DevTools Protocol; the page is kept between steps, reused without a url, closed by `close: true` or after two idle minutes (`Desktop/HeadlessBrowser.cs`) |
| Reading the web | `fetch`, `render` (after the page's scripts) and `web_search` |
| File and folder work | `read_file`, `write_file`, `edit_file`, `find_files`, `search_text` |
| Opening things | `open`, `focus_window`, `window`, `open_url`, and `open_path` (a file or folder with its usual app, reviewed, never programs or scripts) |
| Clipboard | `clipboard` reads (reviewed) or writes the clipboard |
| Multi-action turns | Several tool calls in one reply are executed in order (`Models/ChatClient.cs`, `ChatStream.cs`) |
| Streaming with a visible effect | The frame is captured after each batch, hashed, and only sent when it changed; a repeated frame is described instead of re-sent |
| Retries and backoff | 429/5xx and lost connections are retried twice with a short wait (`Retry-After` respected, 2 s cap); a redirect refusal or a bad key is never retried |
| Agent loop with a plan | `Agent/AgentGoal.cs`, `Agent/AgentService.cs`: a plan shown in the bar, step and time limits, automatic continuation turns, the `STATUS:` protocol |
| Realtime voice | `Models/RealtimeLive*.cs`: audio out, interruption (`Hush`), unchanged-frame hints; `Voice/VoiceService.cs` gates the microphone while it speaks |
| Codex subscription path | `Models/Subscription*.cs` over the Codex app-server (JSON-RPC on stdio), with ephemeral threads and the same desktop tool |
| Multiple providers | ChatGPT (Codex), OpenAI Realtime, Gemini Live, OpenRouter, Vercel, custom Chat Completions gateways, Ollama, LM Studio/MonstarX, MiniCPM |
| Reasoning effort | A Settings choice, normalized per provider (`ChatCallbacks.Effort`) |
| Keep-alive of the session | A configurable idle window (5 min by default) before the warm connection is dropped |
| Persistent ChatGPT thread (opt-in) | `Subscription` resumes the kept thread (`thread/resume`) after a restart; the id and its model live in the preferences, the Agent settings toggle it and a new conversation clears it; a replaced thread goes to a short history (`Models/ThreadHistory`, 8 entries) that Settings lists to resume, or to start a new thread |
| Several monitors | `Desktop/Monitors.cs`: the union of every screen, with the primary screen as fallback; the review panel opens on the target monitor |
| Observability | `Infrastructure/Timing.cs` and the diagnostic log for capture and request timings |
| Own cursor during actions | `Desktop/CursorOverlay.cs`: a layered, click-through window drawing Piloto's cursor (white arrow, dark outline) that follows the pointer with a short ease; the system cursor is hidden while a batch runs (a counter keeps nested batches right) and restored at the end |
| GPU screen capture | `Desktop/GraphicsCapture.cs`: Windows Graphics Capture (a D3D11 shared surface per monitor, stitched into the virtual desktop) with the CPU capture as fallback; the system cursor stays out of the frame and the app draws it. The solution targets `net10.0-windows10.0.19041.0` for the WinRT projection |
| Subagents (first slice) | The `delegate` action: a read-only sub-agent on a second live client of the same provider, with a short turn, the filtered tool (`Actions/Subagent.cs`) and its own nested step run (`Actions/SubagentRunner.cs`, `ActionService.RunSubagentSteps`); it can search and read (MCP resources and prompts too, never an MCP tool) but never change the computer, and its turn is stopped after 2 minutes; consecutive delegate steps of one batch run at the same time, each then limited to stateless reads; a JSON task may name the research or review role and a name keeps that sub-agent for later tasks of the turn; act true lets it change the desktop through its own guard (the same confirmations, never in parallel) |

## What was not ported, and why

| Skydive capability | Why not |
| --- | --- |
| Subagent teams (several agents writing in parallel) | The read-only delegated research is ported (above); the Codex engine also runs several agents per conversation that write at the same time, which needs an orchestration layer over the one bar and one desktop |
| MCP servers and plugins | The `mcp` action lists and uses the tools, resources and prompts of the MCP servers the user configures in `mcp.json` (stdio or Streamable HTTP, reviewed; env, cwd, `${NAME}` in env values and headers, and the server's instructions shown with its tools; a remote server that answers 401 can be signed in with OAuth: discovery, PKCE, token store and refresh, `{"server":"x","authorize":true}` opens the browser). Plugins of the ChatGPT app itself (a marketplace, OAuth connectors) are still out: they need a UI and per-plugin auth |
| The rest of the native CUA runtime | The GPU capture is ported (above); the ChatGPT CUA also has its own D3D/D2D overlay (status pills, cursor), cached capture sessions, multi-region screenshots with ids, and a helper process protocol. These are incremental on top of what Piloto has and are not ported yet |
| Hardware (Work Louder keyboard, HID topology) | Needs the physical devices |
| The full chat UI (threads, sidebar, settings pages) | Piloto is a bar by design, not a chat window |
| Remote control from a phone | Needs a hosted relay; Piloto is a local desktop app |
| Global dictation hotkey into any app | Ported in a simple form: Ctrl + Alt + D starts the transcribing microphone and the phrase is typed into the app you were in (it needs a transcriber); it keeps listening until stopped again, like Skydive's dictation |
| ChatGPT web backend endpoints | Skydive is the ChatGPT app; Piloto is a client of model APIs, so those services have no equivalent here |

## Verification

The unit suite (`dotnet test tests/Piloto.Tests`, 563 tests) covers the ported logic. The modes of
`tests/Piloto.DesktopTests` that could run on this machine were run and passed: `--check` (voice
and Whisper), `--browser-live` (the hidden page kept between calls, against real Chrome),
`--mcp-live` (a real MCP server process over stdio), `--dictate-test` (dictation typing into a
target window), `--settings-test`, `--tray-test`, `--ui-audit` (every screen, both themes, 958
controls), `--theme-test`, `--bar-test`, `--review-test`, `--guide-test`, `--overlay-test`, `--capture-test` (the GPU
capture against the CPU one: same size and pixels, ~50 ms against ~200 ms), `--cursor-test` (our cursor follows
the pointer and hides again) and `--delegate-test`
(the delegated sub-agents end to end with fake live clients: parallel research, a named teammate kept for two tasks, an acting sub-agent whose write step opens the bar's review and is confirmed, filtered tools, refused click and MCP tool, clients closed).
What needs hardware or a person (a spoken phrase into the microphone, multi-monitor pointing,
audible Realtime output) is still manual.

## Known limits

- The Skydive analysis is static: endpoints are strings in bundles, not observed traffic.
- Hardware-dependent work (multi-monitor pointing, Realtime audio output, the browser) is covered by
  the manual modes in `tests/Piloto.DesktopTests` when it can be (for example `--browser-live`).
- A resumed thread keeps the dynamic tools it was created with (the protocol's resume takes no tool schema); the kept
thread records the app version that made it, so after an update a new thread is started instead of resuming an old one.
- The OAuth login of an MCP server is tested with fake authorization servers and the real loopback callback; the whole round trip with a real browser and a real connector was not run here.
- The remaining large items above are architectural, not small gaps: they need a design
  decision before code.