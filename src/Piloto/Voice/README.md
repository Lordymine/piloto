# Voice — microphone, transcription (local and in the cloud) and voice output

Namespace `Piloto.Voice`.

## What it does
Turns on the bar's microphone and turns speech into text. On the wake-word path ("Piloto, …"), `VoiceInput` records
16 kHz mono, `Speech` splits it into utterances and each utterance goes to local Whisper or to a cloud transcriber (Groq or
Gemini), with fallback between providers and then local Whisper (`SpeechRouter`) and a gate that does not upload clips
without speech (`CloudGate`). It also holds the live client's microphone (direct voice to the model) and the voice output of
the live conversation (`LiveSpeaker`, 24 kHz, with the `EchoGate` echo gate).

## Who transcribes the voice
`VoiceService.Listen` (`VoiceService.cs`) picks the path on each microphone click. Called by: `Bar/MicButton` and the
`mic.Click` of `App/BarWindow`, "listen on open" in `Bar/CapsuleBar.Layout.cs`, the "Save connection" that starts listening in
`Settings/SettingsWindow.Lifecycle.cs`, the microphone of the Gemini Live connection (`ConversationService.ToggleConversation`, in
`Conversation/ConversationService.cs`) and the spoken command "desligar microfone" (`VoiceService.OnSpeech`, in this
file; the other spoken commands — "cancelar", "confirmar" — live in the same method):
1. Live conversation on with ChatGPT via Codex → `Conversation.ToggleConversation` (Gemini Live listens).
2. Wake word off (`TranscribedVoice` false) → **client microphone**: `ToggleClientVoice` →
   `StartClientVoice` → `ConnectionService.Connect` → `ILiveClient.VoiceReady` → blocks into `ILiveClient.Audio`. OpenAI
   Realtime, Gemini Live and MiniCPM hear the audio (the model "transcribes"); ChatGPT with local voice and the Vercel and
   custom gateways transcribe in the client with `ChatCallbacks.CloudTranscribe` = `VoiceService.CloudTranscriber` (when
   `CloudVoice`) or with local Whisper; Ollama and Studio, local Whisper only.
3. Wake word on for a Whisper connection (`TranscribedVoice = WhisperVoice && wakeWord`) → **`new VoiceInput`**:
   `Speech` splits the utterances, `CloudGate.Worth` blocks clips without speech, `SpeechRouter.Transcribe` (cloud with fallback) or
   `VoiceInput.Decode` (local Whisper) transcribes, and the text goes back to `VoiceService.OnSpeech` → `ActionService.Work`.

The cloud only comes in when `VoiceService.CloudVoice` is true: switch on (`Bar.CloudOn`), usable key
(`ConnectionService.CloudKeyUsable`) and eligible connection (`ConnectionService.CloudVoiceEligible`). The order is that of
`SpeechRouter.Shared` (`CloudSpeech.cs`): the chosen one (`CloudChoice`, from the `cloudVoice` preference), the others in the list
with a usable key, then local Whisper. Full map in `docs/architecture.md`, "Who transcribes the voice".

## Depends on
- `App/PilotService`, `PilotServices` — base of `VoiceService` and access to the other services (Connection, Actions, Conversation, Bar).
- `Connection/ConnectionService` — active provider, live client (`Connect`), Groq and Gemini keys, `CloudVoiceEligible`.
- `Connection/CloudKeyDialog` — consent and key dialog of the cloud transcriber.
- `Conversation/ConversationService` — the microphone button opens the live conversation; `GeminiVoiceBlock` filters the echo.
- `Actions/ActionService` — `Work`, `StopAll`, review (`ReviewToken`, `Approval`), `Release`, `WatchEscape`.
- `Models` — `ILiveClient`, `RealtimeLive`, `LocalServices` (local server transcription, `Cleaned`).
- `Settings/SetupGuide` — path of the Whisper model (`WhisperPath`).
- `Infrastructure` — `DiagnosticLog`, `Languages`, `I18n`.
- Packages: NAudio (microphone and speaker), Whisper.net (local Whisper).

## Used by
- `App/BarWindow`, `App/PilotService` — 40 ms tick (`VoiceService.Tick`) and access to the service.
- `Bar/CapsuleBar`, `Bar/MicButton` — microphone button (`Listen`, `Listening`) and access to the service.
- `Settings/VoiceSection`, `SettingsWindow` — choice of the cloud transcriber (`SetCloud`, `CloudChoice`).
- `Connection/ConnectionService` — `CloudTranscriber`, `VoiceInput.Decode`, `Audio` in the client callbacks; `SetCloud` on load.
- `Conversation/ConversationService` — `Audio`, `Speech.Rms`, `LiveSpeaker`/`IVoiceOutput`, `EchoGate`, `CloudSpeech.Usable`.
- `Models/ChatClient` — cloud and local transcription of the client's voice.
- `Actions/ActionService` — `ReviewChanged`, `StopVoice`, `Listening`.

## Files
| File | What it holds |
|---|---|
| `VoiceService.cs` | `VoiceService`: microphone button, wake word (`OnSpeech`, `Intent`), live client microphone |
| `VoiceService.Cloud.cs` | Part of `VoiceService` with the cloud choice and key: environment keys, dialogs (`AskCloudKey`), `SetCloud`, `CloudTranscriber` |
| `VoiceInput.cs` | `VoiceInput`: transcribing microphone (NAudio 16 kHz → `Speech` → `SpeechRouter` or local Whisper), review generations |
| `Speech.cs` | `Speech` (splitting into utterances, with early recognition) and `NoiseGate` (adaptive threshold) |
| `Audio.cs` | `Audio`: 20 ms blocks with review generation, PCM ↔ float and WAV conversions |
| `CloudSpeechProvider.cs` | `CloudSpeechProvider`: abstract base of the cloud transcribers (key, WAV, HTTP, 429, error classification) |
| `CloudSpeech.cs` | `ISpeechProvider`, `GroqSpeech`, `GeminiSpeech`, `CloudSpeech` (instances and keys), `SpeechRouter` (fallback), `SpeechFailure`, `SpeechException` |
| `CloudGate.cs` | `CloudGate`: only uploads clips with enough speech to the cloud (0.5 s / 0.8 s) |
| `LiveSpeaker.cs` | `IVoiceOutput`, `LiveSpeaker` (24 kHz speaker), `MemorySpeaker` (tests), `EchoGate` (half duplex) |

## Points of attention
- Cloud hierarchy: `ISpeechProvider` ← `CloudSpeechProvider` (abstract; the derived class supplies `Id`, `Name`, `MissingKey`,
  `Request`, `Read`) ← `GroqSpeech` (Whisper large v3) and `GeminiSpeech` (gemini-transcribe-1, reads the response before the
  status). The two instances live in `CloudSpeech.Groq`/`CloudSpeech.Gemini`, with a single 25 s `HttpClient`.
- Fallback: chosen → the others in `SpeechRouter.Shared` with a usable key, in list order → local Whisper.
  A long 429 pauses the provider; a key error is never hidden. The log never carries text or keys.
- New cloud transcriber: a class derived from `CloudSpeechProvider`; in `CloudSpeech.cs` the key, the instance, the id in
  `CloudSpeech.Provider`/`Name` and the position in `SpeechRouter.Shared`; the encrypted key slot in `preferences.json` (like
  `groqSecret`) is saved and restored by `ConnectionService` (`SaveGroqKey`, `Load`, `CloudKeyUsable`), and the id must be
  accepted by `ConnectionService.CloudVoiceChoice`/`WriteCloudVoice`, `VoiceService.SetCloud` and
  `Settings/VoiceSection`. Step-by-step list in `docs/architecture.md` ("How to…").
- Review: every block and clip carries the review generation; when it changes, nothing old is sent or delivered,
  and a clip captured during a review is only transcribed locally.
- `VoiceInput` and the client microphone receive blocks on the NAudio thread; everything that touches the UI goes through `Post`.
- Tests never play audio: they use `MemorySpeaker` (`ConversationService.SpeakerFactory`) and `VoiceService.KeyAnswer`.
