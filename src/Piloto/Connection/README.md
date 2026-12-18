# Connection — the model connection, keys and preferences

Namespace `Piloto.Connection`.

## What it does
Keeps which model connection is active (ChatGPT via Codex, OpenRouter, Vercel, custom, Ollama, Studio, MiniCPM, Gemini Live,
OpenRouter Live or OpenAI Realtime) and creates its live client on demand (`Connect`), with
the callbacks that depend on the provider. Reads and writes `preferences.json`, encrypts the keys with DPAPI, loads and saves the
settings (save handlers, account and gateway models) and decides where cloud transcription is allowed.

## Depends on
- `App/PilotService`, `PilotServices`, `PilotContext` — service base, live config, key store, isolated test mode.
- `Models` — the clients (`Subscription`, `RealtimeLive`, `OpenRouterClient`, `VercelClient`, `CustomGatewayClient`, `Gemini`,
  `LocalVision`, `MiniCPM`), `ChatCallbacks`, `CodexServer`, `LocalServices`, `ChatRequests`.
- `Actions/ActionService` — `BindRequest` (the request's callbacks), `StopAll`, takeover watch.
- `Agent/AgentService` — agent mode, `BeginGoal`/`EndGoal`, plan and limits.
- `Voice` — `CloudSpeech` (transcriber keys), `VoiceService` (`CloudTranscriber`, `SetCloud`), `VoiceInput.Decode`, `Audio`.
- `Conversation/ConversationService` — the Gemini Live connection's voice (`AttachGeminiVoice`), voice prompt.
- `Bar`, `Ui` — theme and buttons of the key dialog; `Settings/SetupGuide` — Whisper path.
- `Infrastructure` — `Languages`, `GatewayUrl`, `DiagnosticLog`; `Compat/Js`.

## Used by
- `Actions/ActionService` — `Connect`, `AskLive`, `Busy`, `Turn`, `StopChat`, `Warm`, idleness.
- `Voice/VoiceService` — `Connect`, keys (`GeminiKey`, `SaveGroqKey`, `SaveGeminiKey`), `CloudKeyDialog.Ask`.
- `Conversation/ConversationService` — Gemini key, provider, `Connecting`, `Providers.ModelSettings`.
- `Settings` — connection and voice sections (`SaveSettings`, `AccountModels`, `GatewayModelsFor`, `Providers.Credentials`, `KeyPage`).
- `App` — loading at startup (`Load`), tray and window; `Bar` — connection state.
- `Models`, `Infrastructure/Permissions` — `Providers`, `IKeyStore`. (The preferences file, `Preferences`, lives in
  `Infrastructure/Preferences.cs`.)

## Files
| File | What it holds |
|---|---|
| `ConnectionService.cs` | `ConnectionService` (provider, `StopChat`, `Load`, `Activate`, keys, cloud eligibility) and the `ModelChoice` record |
| `ConnectionService.Client.cs` | The part with `Connect`: the connection's callbacks (`NewCallbacks`) and each provider's client (`NewClient`) |
| `ConnectionService.Settings.cs` | The part with the settings handlers: `SaveSettings`, `WriteCloudVoice`, `AccountModels`, `GatewayModelsFor` |
| `Providers.cs` | `Providers` (ids, slots, variables, models, `SaveConfig`, `ReadKey`), `IKeyStore` and `WindowsKeyStore` (the keys with DPAPI) |
| `CloudKeyDialog.cs` | `CloudKeyDialog`: the consent and key dialog for Groq or Gemini |

## Watch out
- The environment variable always wins over the saved key; isolated tests read no real credentials (`Providers.IsolatedEnv`).
- There is a single Gemini key for the Gemini Live connection, cloud transcription and the live conversation (`geminiSecret`).
- After a failed activation, `Provider` stays empty so no request goes to another provider.
- The callbacks of a closed or replaced client do nothing (`Live()` in `Connect`).
- `ProviderIds` defines indexes used in `Activate` and `KeyPage`: change the order only together with them.
