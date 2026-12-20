# Conversation — hybrid live conversation (Gemini Live talks, the agent acts)

Namespace `Piloto.Conversation`.

## What it does
Implements the "Live conversation" mode (off by default). Gemini Live (`LiveConversation`,
a second client next to the connection's) listens to the microphone, sees the screen (≈1 frame/s), answers in voice and does
simple actions; complex requests are delegated through the `delegar_ao_agente` tool to the connection's agent (ChatGPT via
Codex), which runs through the bar's normal path and returns progress silently. Only the final result requests speech. Explicit status questions still use `estado_do_agente`. With the Gemini Live
connection itself, the mode only gives that connection a voice (no agent behind) and makes it continue when it only announces
an action (`GeminiVoice`).

## Depends on
- `App/PilotService`, `PilotServices` — base of `ConversationService` and access to the services.
- `Voice` — `LiveSpeaker`/`IVoiceOutput` (24 kHz voice output), `EchoGate`, `Audio` (blocks), `Speech.Rms`, `CloudSpeech.Usable`; `VoiceService` (stopping other microphones, level).
- `Connection/ConnectionService` — Gemini key, active provider, `Busy`, `Connecting`, `Client`, `Providers.ModelSettings`.
- `Actions/ActionService` — `Work` (runs the delegated goal), `StopAll`, `ModelFrame`, `Guard`, `Execute`/`Recover`, review.
- `Agent` — `AgentGoal` (prompt, `ParseReply`, `Outcome`), plan (`ShownPlan`, `PlanItem`), current goal.
- `Models` — `LiveClientBase`, `GeminiWire`, `GeminiSocket`/`IGeminiSocket`, `ScreenStream`, `Gemini`, `ILiveClient`.
- `Actions` — `Step`, `StepRules`, `DesktopCommands.DesktopTool` (Gemini's desktop tool).
- `Infrastructure/DiagnosticLog`, `Infrastructure/I18n`, `Compat/Js`.

## Used by
- `Voice/VoiceService` — the microphone button calls `ToggleConversation`; `GeminiVoiceBlock` filters the client's microphone.
- `Connection/ConnectionService` — `AttachGeminiVoice`/`DetachGeminiVoice`, `GeminiVoicePrompt`, `LiveConversationOn`.
- `Actions/ActionService` — `NoteReply`, `GeminiContinues`, `GoalFinished`, `GoalStopped`, `QuietRequest`, `ReviewChanged`.
- `Agent/AgentService` — `GoalProgress` on each plan shown.
- `App/BarWindow`, `App/TrayMenu` — 40 ms tick, global shortcut (Ctrl+Shift+Space), end on hide or close.
- `Bar/MicButton` — a long press opens or closes the conversation.
- `Settings/VoiceSection` — `ApplyLiveSettings` (turning the mode on, "I'm wearing a headset").

## Files
| File | What it holds |
|---|---|
| `ConversationService.cs` | `ConversationService`: start and end of the session (`StartConversation`, `Callbacks`), microphone with echo gate, shortcut |
| `ConversationService.GeminiLive.cs` | Part with the Gemini Live connection's own voice: `AttachGeminiVoice`, `DetachGeminiVoice`, `GeminiContinues`, `GeminiVoiceBlock` |
| `ConversationService.Delegation.cs` | Delegation part: `PendingGoal`, `RunAgentGoal`, `GoalFinished`/`GoalStopped`/`GoalProgress`, `DelegateGoal` |
| `LiveConversation.cs` | `LiveConversation` (Gemini Live client: setup, connection, messages, local commands "pare"/"encerrar conversa") |
| `LiveConversation.Tools.cs` | Part of `LiveConversation` with the tool calls (`Handle`: desktop, `delegar_ao_agente`, `estado_do_agente`, `parar_agente`) and the answers |
| `ConversationCallbacks.cs` | `ConversationCallbacks` (what the conversation asks of the app) and `ConversationCall` (the open delegation call) |
| `GeminiVoice.cs` | `GeminiVoice`: voice-mode prompts of the Gemini Live connection and the announcement check |
| `AgentOutcome.cs` | `AgentOutcome`: how a delegated goal ended (success, kind, text) |

## Points of attention
- It only exists with the mode on and the ChatGPT via Codex connection (+ Google key) or Gemini Live; `ConversationProblem` says why.
- "GPT Realtime" (`Models/RealtimeLive`, the "api" connection) is not part of the hybrid conversation: the agent behind is the
  connection's client (Subscription/Codex).
- The user's speech only silences the voice (barge-in); the agent stops only with "pare", Esc, Stop or `parar_agente`.
- While the agent works, Gemini's `desktop` tool is refused; one goal at a time.
- Microphone blocks from a review never reach Gemini; the log carries no audio, spoken text or keys.
- Tests: `VoiceFactory`, `SpeakerFactory` (`MemorySpeaker`), `VoiceWithoutMic`/`FeedVoice`, the `ConversationEvent` event.
