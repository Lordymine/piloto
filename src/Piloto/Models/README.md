# Models — the live AI clients and the transports to the providers

Namespace `Piloto.Models`.

## What it does
Implements each "client" the connection creates: ChatGPT by subscription (Codex), Gemini Live,
OpenAI Realtime, Chat Completions (OpenRouter, Vercel AI Gateway, custom gateway), local vision (Ollama/Studio)
and MiniCPM. All of them take typed requests and microphone audio, capture the screen through the callbacks, send it to
the model and run the desktop steps it returns. This folder also holds the transports (WebSocket, the Codex process,
HTTP with Node fetch semantics), the reading of SSE streams and the local services (Whisper, Ollama, Studio, MiniCPM).

## Depends on
- `Compat/` (`Js`, `Unicode17`) — JavaScript semantics (JSON parse/stringify, trim, truthiness)
- `Actions/` (`DesktopCommands`, `StepRules`, `Step`, `Map`, `Pointing`) — the "desktop" tool, the Windows prompt and step validation
- `Agent/` (`AgentGoal`) — agent mode: the `plan` field and the extra actions
- `Connection/` (`Providers`) — model catalogs (Codex, OpenRouter, Live) and the isolated environment
- `Local/` (`LocalCommands`) — local commands recognized in transcribed speech
- `Voice/` (`NoiseGate`, `Audio`) — the noise gate and the WAV of the `SpeechSegmenter`
- `Desktop/` (`WindowsApps.Pin`) — pins the catalog of installed apps while Gemini and RealtimeLive validate a batch
- `Infrastructure/` (`Languages`, `AppVersion`) — the Whisper language and the app version reported to Codex

## Used by
- `Connection/ConnectionService` — creates the client of the chosen connection (and the sockets), builds `ChatCallbacks` and validates keys/catalogs
- `Actions/ActionService` — wires the capture, observation and step-execution callbacks to the clients
- `Voice/VoiceService`, `Agent/AgentService` — send audio and requests to the current `ILiveClient`
- `Conversation/` — `LiveConversation` derives from `LiveClientBase` and uses `GeminiWire`/`ScreenStream`; `ConversationService` wires the Gemini voice
- `Settings/` — local model discovery, OpenRouter/Vercel catalogs and the gateway URL; `SetupGuide` checks Codex and the services
- `Desktop/` (`RecordingService`, `WindowsControls`) — `HelperEnvironment` for FFmpeg/ffprobe
- Others (`Actions/Step`, `PointerTolerance`, `App/PilotContext`, `Voice/VoiceInput`) — `LocalServices.Truthy`/`Endpoint`/`Cleaned` as utilities

## Files
| File | Contents |
|---|---|
| `LiveClientBase.cs` | `LiveClientBase`: abstract base of every live client (Close/Fail cycle, `ILiveClient`, `IDisposable`) |
| `ChatClient.cs` | `ChatClient`: the Chat Completions turn (`Ask` and its parts: local transcription, body, send, tool call, answer) |
| `ChatGateways.cs` | The `ChatClient` subclasses: `OpenRouterClient`, `WhisperGateway` → `VercelClient`, `CustomGatewayClient` (and the model catalogs) |
| `ChatCallbacks.cs` | `ChatCallbacks` (what the connection passes to a client), the `ChatRequest` delegate, `ChatRequests.Fetch` and the `ILiveClient` interface |
| `SpeechSegmenter.cs` | `SpeechSegmenter`: splits microphone speech into turns at pauses, with early transcription |
| `ChatStream.cs` | `ChatStream.Read`: strict reading of the chat completions response (JSON or SSE) |
| `Subscription.cs` | `Subscription`: ChatGPT by subscription through the Codex CLI app-server (thread start, voice, `Ask`) |
| `Subscription.Events.cs` | `Subscription` (partial): the app-server notifications of a turn (`Receive`, `item/tool/call`, `turn/completed`) |
| `CodexServer.cs` | `ICodexTransport` and `CodexServer`: the `codex app-server` process with JSON-RPC over stdio |
| `CodexEnvironment.cs` | `CodexEnvironment` (strips provider keys from the Codex child) and `HelperEnvironment` (minimal FFmpeg environment) |
| `Gemini.cs` | `Gemini` (Gemini Live, Google or OpenRouter): state, turns, `Ask`, `Receive` (session events), interruption |
| `Gemini.Session.cs` | `Gemini` (partial): the session — `Connect`/`Open`, retry on 503, socket messages, renewal, `Disconnect` |
| `Gemini.Tools.cs` | `Gemini` (partial): the "desktop" tool calls (`Execute`: validation, repeated input, results with the new screen) |
| `ScreenStream.cs` | `ScreenStream`: the Gemini Live screen video (one capture at a time, at most one per second) |
| `GeminiWire.cs` | `GeminiWire`: builds and reads the messages of the Live (Google) / Realtime (OpenRouter) protocol |
| `GeminiSocket.cs` | The `IGeminiSocket` interface and `GeminiSocket`: `WebSocketTransport` with those events (Gemini, live conversation, MiniCPM) |
| `RealtimeLive.cs` | `RealtimeLive` (OpenAI Realtime), `IRealtimeSocket`, `RealtimeCallbacks`; `RealtimeLive.Instructions` is the shared prompt |
| `RealtimeLive.Events.cs` | `RealtimeLive` (partial): the server events (`Receive`: speech, `response.done`, tool calls) |
| `RealtimeSocket.cs` | `RealtimeSocket`: `WebSocketTransport` with the `IRealtimeSocket` events |
| `RealtimeWire.cs` | `RealtimeWire.Models`: Realtime models offered in Settings |
| `WebSocketTransport.cs` | `WebSocketTransport`: abstract WebSocket base with the behavior of Node's ws |
| `LocalVision.cs` | `LocalVision`: local vision with Ollama or MonstarX Studio and local Whisper |
| `MiniCPM.cs` | `MiniCPM`: full-duplex session with the local MiniCPM-o server (captions only) |
| `LocalServices.cs` | `LocalServices`: HTTP for Studio, Ollama, whisper-server and MiniCPM (discovery, health, transcription) |
| `GatewayUrl.cs` | `GatewayUrl.Normalize`: validates and normalizes the base URL of the custom gateway |
| `OpenRouter.cs` | `OpenRouter.Root`: root URL of the OpenRouter API |
| `Vercel.cs` | `Vercel.Root`: root URL of the Vercel AI Gateway (= `VercelClient.Base`) |

## Hierarchies
```
LiveClientBase (abstract, ILiveClient)            Models/LiveClientBase.cs
├── Subscription                                   Models/Subscription.cs (+ .Events.cs)
├── Gemini                                         Models/Gemini.cs (+ .Session.cs, .Tools.cs)
├── RealtimeLive                                   Models/RealtimeLive.cs (+ .Events.cs)
├── ChatClient                                     Models/ChatClient.cs
│   ├── OpenRouterClient                           Models/ChatGateways.cs
│   └── WhisperGateway (abstract)                  Models/ChatGateways.cs
│       ├── VercelClient                           Models/ChatGateways.cs
│       └── CustomGatewayClient                    Models/ChatGateways.cs
├── LocalVision                                    Models/LocalVision.cs
├── MiniCPM                                        Models/MiniCPM.cs
└── LiveConversation                               Conversation/LiveConversation.cs

WebSocketTransport (abstract)                      Models/WebSocketTransport.cs
├── GeminiSocket (IGeminiSocket)                   Models/GeminiSocket.cs
└── RealtimeSocket (IRealtimeSocket)               Models/RealtimeSocket.cs
```

## Things to watch
- JavaScript semantics: the code mimics JavaScript (error messages, `===`, truthiness, microtasks).
- Threading: sockets, `CodexServer` and callbacks deliver their events on the `SynchronizationContext` of whoever created
  them (the bar's UI thread). The clients are not thread-safe; do not call them from another thread.
- Stale turns: `Subscription` and `RealtimeLive` use `Generation`; the others use the turn's cancellation. Every
  continuation checks `Closed`/the current turn before touching the bar.
- `Fail` only reports the first error while the client is open; after `Close`, late errors are silent.
- Drop in the middle of a session (Gemini, `Gemini.Session.cs`): the socket's `Closed`/`Errored` → `Fail` → `Close` + `Report` →
  `ChatCallbacks.Error`, which `ActionService.BindRequest` wires to `StopAll` (the client is disposed by
  `ConnectionService.StopChat`). There is no automatic reconnection: the next request creates another client. The renewal
  requested by the server (`goAway` → `RenewIfIdle`) and one retry on a 503 from the upgrade (`RetryOnce`) are the only
  reconnections on their own. Details in `docs/architecture.md`, "Gemini Live session drop".
- Where each client builds the tool and the prompt (all start from `DesktopCommands.DesktopTool` and
  `DesktopCommands.WindowsPrompt`, in `Actions/DesktopCommands.cs`; in agent mode, `ChatCallbacks.Tool` applies
  `AgentGoal.Tool` and `ChatCallbacks.AgentSuffix` appends the agent prompt):
  - `Gemini` — `GeminiWire.Setup` (`GeminiWire.cs`), sent in `Gemini.Session.cs` when the socket opens; the prompt is the
    `WindowsPrompt` built in the `GeminiWire` constructor;
  - `RealtimeLive` — the `session.update` in the constructor's `Opened` (`RealtimeLive.cs`), with `RealtimeLive.Instructions`;
  - `ChatClient` (and OpenRouter, Vercel, custom) — `ChatClient.Opening` (system message with
    `RealtimeLive.Instructions`) and `ChatClient.RequestBody` (the `tools` field with `cb.Tool`), called by `ChatClient.Ask`;
  - `Subscription` — `Subscription.Start` (`thread/start` with `baseInstructions` and `dynamicTools` = `cb.Tool`);
  - `LocalVision` — `LocalVision.SystemMessage` and each round's prompt (`RoundPrompt`), called by `LocalVision.Ask`;
  - `MiniCPM` does not receive the tool (captions only); `LiveConversation` builds its own in `LiveConversation.Setup`.
  The model's answer becomes steps through the `Act` callback (`ChatCallbacks.Act`), which `ActionService.BindRequest` wires to
  the executor (`Executor.Act`, `Actions/Act.cs`).
- The tests swap the socket factories, `ChatRequest`, `CodexServer.Spawn` and `LocalVision.RequestTimeout`; keep
  these seams when changing the constructors.
