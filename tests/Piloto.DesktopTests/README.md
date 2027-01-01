# Piloto.DesktopTests

A separate executable (`WinExe`, .NET 10, WinForms + WPF) with the test and diagnostic modes that **touch the screen, the
mouse, the keyboard, Paint or real connections**. **It does not run in CI**: each
mode is started by hand, with the machine free. The automated tests (xUnit) live in `tests/Piloto.Tests`, which
this project also compiles (`Compile Include="..\Piloto.Tests\**\*.cs"`, except the `Xunit/` folder) to use the test doubles
(`Scenarios.MockCodex`, fake sockets, `CloudSpeechFakes`, `TestEnvironment`).

## Build and run

```powershell
dotnet build tests/Piloto.DesktopTests/Piloto.DesktopTests.csproj
bin/DesktopTests/net10.0-windows/Piloto.DesktopTests.exe --<mode> [values] | Out-Host
$LASTEXITCODE
```

- The output goes to `<root>/bin/DesktopTests/net10.0-windows/` (three folders below the root, like the app's, which finds
  `models/` by going up three folders). The mode makes the repository root (where `Piloto.sln` is) the current directory, so
  `obj/...` in the logs is always relative to the root.
- It is a `WinExe`: it doesn't open a console. Redirect or pipe the output (`| Out-Host`, `> obj/tmp/log.txt`) to see the log and
  wait for the end.
- **Choosing the mode** (`Program.cs`): runs the mode of the first flag in the `Modes` list found on the command line, in the
  list's order. Without a known flag, it prints the usage with every flag and exits with **2**.
- Two flags are not modes: `--uia` (the app starts this executable as its UI Automation helper, on an MTA thread;
  with `--dry-run`) and `--fixture` (the target window that `--desktop` opens).
- **Exit code**: the value of `Environment.ExitCode` at the end of the mode. `0` passed; `1` failure or exception; `2` wrong usage or
  missing prerequisite (incomplete connection, missing key, profile screen that didn't appear, `--ui` layout); `3`
  measured result below the threshold (pixels, windows, cases); `4`–`6` specific `--wake` checks. At the end, the mode
  prints `[--flag] OK|FAIL · exit N · X s`.

## The `TestMode` base

`TestMode.cs` holds what every mode does:

- **Flag** (`Flag`) and **arguments** (`Args`, `Value(flag)` for the value after a flag).
- **Isolation**: `Run` turns on `PilotContext.Isolated`, so the run doesn't read or write the user's preferences, keys,
  environment, logs or microphone. Only the diagnostics that deliberately read the user's own connection return
  `Isolated => false`: `--models`, `--vision-probe`, `--voice-test`, `--subscription-test`, `--codex-account`.
  (`--agent-run` and `--live-run` stay isolated, but read only the chosen *model* from `preferences.json`, without writing.)
- **Exit code and report**: `Run` times the run, runs `Execute`, prints the `[flag] OK|FAIL` line and returns
  `Environment.ExitCode`. An exception outside the bar is not caught: the process ends with a failure.
- `BarMode` (in the same file) is the base of the modes that run inside the bar: `Prepare` → builds the `TestPilot` →
  `Start` (attaches the test, usually on `Shown`) → message loop until the test closes the bar. `MessageLoop => false`
  checks without showing the bar (`--mock`, `--check`, `--wake`).
- `TestPilot` (`TestPilot.cs` + one part per `*Tests.cs` file) is the bar under test: a `BarWindow` subclass that
  exposes the services' state with the tests' old names.

## Modes

"Touches" says what changes outside the process: screen (windows, captures), mouse, keyboard, Paint/apps, network. No mode touches
the system mixer or volume.

Where each piece of a mode lives: the **mode class** (derived from `TestMode`/`BarMode`, with `Flag` and `Execute`) lives in one
of the four `Modes/*.cs` files — `Modes/BarModes.cs` (the interface modes inside the bar: `--agent-test`, `--theme-test`,
`--bar-test`, `--review-test`, `--realtime-test`, `--live-test`, `--settings-test`, `--settings-nav`, `--voice-choice`,
`--state-regression`, `--ui-audit`, `--record-test`, `--guide-test`, `--tray-test`, `--ui`, `--overlay-test`),
`Modes/DesktopModes.cs` (real apps, Chrome, Paint, Calculator, `--agent-run`, `--live-run`), `Modes/ToolModes.cs`
(diagnostics) and `Modes/VoiceModes.cs` (`--mock`, `--check`, `--wake`); the **test body** is a part of `TestPilot`
in a `*Tests.cs` file, which is the file in parentheses in the table (when the mode has no body of its own, the file shown is the
`Modes/*.cs` one). A new mode must also be added to the `Modes` list in `Program.cs`.

| Flag | Class (body file) | What it proves | Touches | Requires / cautions |
|---|---|---|---|---|
| `--agent-test` | `AgentTestMode` (`AgentUiTests.cs`) | Agent mode loop with fake clients: continuation until `STATUS: done`, plan, question, idle continuations, step and time limits, Stop, mode off | Screen (bar; `obj/agent-plan.png`) | Nothing; no network |
| `--theme-test [light\|dark]` | `ThemeTestMode` (`ThemeTests.cs`) | Light/dark theme switched live; colors of the bar (4 states), Settings, the guide and the review card | Screen (captures in `obj/ui-004/`) | Nothing; the card is canceled, nothing is typed |
| `--bar-test` | `BarTestMode` (`BarUiTests.cs`) | Capsule: icons, another instance is never a target, local command typed once (into a recorder), canceling sends nothing, Markdown, link (recorder), Settings | Screen (captures in `obj/`) | Nothing; no real key |
| `--review-test` | `ReviewTestMode` (`DesktopTests.cs`) | Review: focus, cancel by voice, expired accept, stale confirmation, timeout | Screen (capture for the proposal) | Nothing; no step executed |
| `--realtime-test` | `RealtimeTestMode` (`RealtimeUiTests.cs`) | OpenAI Realtime through `connect()` with a fake socket: image, review, audio blocked during review, interruption, empty id, Stop, no key | Screen (bar, card) | Nothing; no network |
| `--live-test` | `LiveTestMode` (`LiveUiTests.cs`, `ConversationUiTests.cs`) | `connect()` wiring: second command, late events, Stop during a batch, takeover, global Esc, disarming in `execute()`; then the live conversation with a fake Gemini | **Real mouse** (takeover and `move` steps), global Esc | Mouse still; the pointer returns at the end |
| `--settings-test` | `SettingsTestMode` (`SettingsUiTests.cs`) | Settings: providers, validation, tabs, save/close, first run, remove key, Groq, encrypted Gemini card, Live conversation | Screen (Settings window) | Temporary preferences in `%TEMP%`; fake keys |
| `--settings-nav` | `SettingsNavMode` (`SettingsNavTests.cs`) | Settings by keyboard: menu, ↑/↓/Enter, Tab in visual order, Esc, question before discarding | Screen; keys posted only to its own window | Temporary preferences |
| `--voice-choice` | `VoiceChoiceMode` (`VoiceChoiceTests.cs`) | The Gemini transcriber stays chosen on the ChatGPT connection on restore, in Voice and on save | Screen (Settings) | Temporary preferences; fake key, nothing sent |
| `--state-regression` | `RegressionMode` (`RegressionTests.cs`) | The 3 state bugs of 12/16: speech doesn't cancel the agent; the transcriber survives a connection change; `cloudVoiceChoice` remembered | Screen (bar) | Temporary preferences; fake sockets |
| `--ui-audit` | `UiAuditMode` (`UiAuditTests.cs`) | Every new screen in both themes: accessible name, visible focus, contrast ≥ 4.5:1, clipped text at 100/125/150 % | Screen (report `obj/ui-004/audit.txt`; captures `obj/ui-005`, `obj/ui-006`) | Nothing |
| `--record-test` | `RecordTestMode` (`RecordTests.cs`) | WebM VP8 24 fps recording, published only on success; 10 s of the real screen within 25 s; Stop leaves no file | **Records the real screen** (temporary folder deleted) | `ffmpeg.exe` and `ffprobe.exe` on the PATH; nothing sensitive on screen |
| `--guide-test` | `GuideTestMode` (`GuideTests.cs`) | Connection guide: simulated permissions, Live route only Gemini, recommendation applied without turning on listening | Screen (`obj/setup-guide.png`) | Nothing; nothing is saved |
| `--tray-test` | `TrayTestMode` (`DesktopTests.cs`) | Tray: pointer modes, local display preview, capture affinity, selected interaction area and hit test, Hide and stop, restore | Icon in the notification area | Nothing |
| `--ui` | `UiMode` (`Modes/BarModes.cs`) | Classic layout (3 boxes) and local screen preview | Screen (capture for the preview) | Nothing |
| `--overlay-test` | `OverlayTestMode` (`DesktopTests.cs`) | The annotation layer appears without changing the foreground window | Screen (layer for a moment) | Nothing |
| `--apps` | `AppsMode` (`AppsTests.cs`) | The app catalog recognizes every title and 9 open requests, without opening anything | Nothing (only reads the catalog) | Nothing |
| `--chrome` | `ChromeMode` (`AppsTests.cs`) | `--apps` + "Piloto, abra o Google Chrome." opens Chrome in the foreground with the bar visible | **Opens Chrome** (stays open) | Chrome installed |
| `--paint-drag` | `PaintDragMode` (`PaintTests.cs`) | The executor's `drag` step draws on the canvas (> 150 pixels) and releases the button | **Paint, real mouse** | Paint closed beforehand; mouse still; closes without saving. `PILOTO_DRAG_SHAPE/TOOL/WAIT/STRAIGHT/TWICE` |
| `--window-test` | `WindowTestMode` (`PaintTests.cs`) | `window` action on Calculator: maximize, restore, minimize, focus, close; the bar is never a target | **Calculator**, focus | Calculator closed beforehand; ends Calculator at the end |
| `--hints-test` | `HintsTestMode` (`PaintTests.cs`) | The agent's control hints read from Paint through UI Automation name ≥ 2 tools | **Paint** (no clicks) | Paint closed beforehand; closes without saving |
| `--desktop` | `DesktopMode` (`DesktopTests.cs`) | Bar on the real desktop: 1 s recording, local commands, review without hiding, park/restore; in the `--fixture` window: typing, UIA map, click, safe key, closed target | **Real keyboard and click** (only in the test window), focus | Mouse still; clear desktop; `ffmpeg.exe` on the PATH |
| `--picker-test` | `PickerTestMode` (`PickerTests.cs`) | A model-like click (without confirmation) on Chrome's first "Abrir perfil" card opens the profile | **Chrome, real mouse** | Chrome showing the profile screen (otherwise exit code 2); `PILOTO_REVIEW=1` keeps the confirmation |
| `--ask-test "request"` | `AskTestMode` (`AskAppTests.cs`) | Typed request through the real path with the real ChatGPT; logs status, plan, reviews (all declined) | Screen (captures **go to OpenAI**), network | ChatGPT sign-in in Codex |
| `--voice-app file.wav` | `VoiceAppMode` (`VoiceAppTests.cs`) | Spoken request through the real path (ChatGPT/Codex); bar kept out of the captures; Chrome really opens | **Chrome**, screen (captures to OpenAI), network | ChatGPT sign-in; reviews declined; `PILOTO_LOCALVOICE=1` uses local Whisper |
| `--agent-run [--sandbox paint] [--front calc] [--via-bar] "goal"` | `AgentRunMode` (`AgentRunTests.cs`) | **Restricted use.** Goal in agent mode through the real path. Without `--sandbox`, every review is declined. With `--sandbox paint`: a plain backdrop covers the screen until the model opens Paint on its own, only steps inside Paint are admitted (without confirmation; a takeover still stops everything); passes with > 2000 pixels, a drawing and Paint opened by the model. `--front calc` opens Calculator first; `--via-bar` types the goal in the bar and sends it like a person | **Real mouse and keyboard, Paint, Calculator**, screen (captures to the model), network | ChatGPT sign-in in Codex (model read from the preferences); Paint and Calculator closed; mouse still; Paint closes without saving. `PILOTO_RUN_PROVIDER=gemini` (+`GEMINI_API_KEY`), `PILOTO_BATCH_SHOTS=1` |
| `--live-run [--sandbox paint] [--stop-only]` | `LiveRunMode` (`LiveRunTests.cs`) | **Restricted use.** Live conversation acceptance: real gemini-4-live session + real agent. Case 1 a simple question; with `--sandbox paint`, case 2 a delegated drawing (`obj/paint-live.png`) and case 3 "Pare." cancels; `--stop-only` skips case 2 | Network; with the sandbox, **mouse/keyboard in Paint**; synthetic voice in `obj/live-run/` | `GEMINI_API_KEY` in the environment; ChatGPT sign-in; Microsoft Maria Desktop voice installed; Paint closed; mouse still. Audio only into a sink, never the speakers |
| `--close-test` | `CloseTestMode` (`CloseAppTests.cs`) | **Restricted use.** Opens Notepad and asks the real ChatGPT "Feche o Bloco de notas."; passes with no Notepad window | **Notepad** (counts and may close every window), network | Goes against the Notepad rule: only with no Notepad open; reviews declined |
| `--mock` | `MockMode` (`Modes/VoiceModes.cs`) | Groq and Gemini against fake servers and the Groq → Gemini fallback | Nothing (the bar doesn't appear) | Nothing; no network |
| `--check` | `CheckMode` (`Modes/VoiceModes.cs`) | Local Whisper transcribes `obj/voice.wav` with the intent "calculadora"; "confirmar" is not a request | Nothing | Local Whisper model; `obj/voice.wav` (made by `synth.ps1`) |
| `--wake` | `WakeMode` (`Modes/VoiceModes.cs`) | The wake word in `obj/wake.wav` arms the bar; approximate spellings arm it; common phrases don't | Nothing | Local Whisper model; `obj/wake.wav` (made by `wake.ps1`) |
| `--models` | `ModelsMode` (`Tools/ModelList.cs`) | Tool: model ids of the user's custom connection (GET `/models`) | Network | Custom connection configured (preferences and key read, not isolated) |
| `--vision-probe` | `VisionProbeMode` (`Tools/VisionProbe.cs`) | Tool: does the custom connection's model see a synthetic red square? | Network (no screen content) | Custom connection; `PILOTO_PROBE_MODEL` |
| `--voice-test file.wav` | `VoiceTestMode` (`Tools/SubscriptionVoiceTests.cs`) | Tool: a real audio turn (PCM16 mono 24 kHz) on ChatGPT; passes if it asks to "open Chrome" (actions only logged) | Network | ChatGPT sign-in; `PILOTO_CHATGPT_MODEL` |
| `--subscription-test` | `SubscriptionTestMode` (`Tools/SubscriptionLiveTests.cs`) | Tool: two real ChatGPT turns with synthetic images (simulated click, new color, memory) | Network | ChatGPT sign-in; `PILOTO_CHATGPT_MODEL` |
| `--codex-account` | `CodexAccountMode` (`Modes/ToolModes.cs`) | Tool: the ChatGPT account signed in to Codex and the models with vision (35 s) | Network | ChatGPT sign-in |
| `--cloud-measure` | `CloudMeasureMode` (`Tools/CloudTools.cs`) | Tool: what the cloud would receive from the clips in `obj/` and synthetic noise, with and without `CloudGate`; always exits 0 | Nothing (nothing is sent) | Clips in `obj/` (optional) |
| `--gemini-test file.wav…` | `GeminiTestMode` (`Tools/CloudTools.cs`) | Tool: one real Gemini transcription per file (text and time) | Network | `GEMINI_API_KEY` (otherwise exit code 2) |

The automated tests run through xUnit in `tests/Piloto.Tests` (`dotnet test`). See also [docs/testing.md](../../docs/testing.md).

## General cautions

- **Never use Notepad as a target.** The safe targets are Paint, Calculator and the `--fixture` window. The only
  exception is `--close-test`, which is for restricted use.
- **Paint closes without saving**: the modes that use it end its processes (no dialog, no file) and refuse
  to start if a Paint is already open (they never touch the user's Paint). The same goes for Calculator.
- **Mouse still** during the real desktop modes (`--live-test`, `--paint-drag`, `--window-test`, `--hints-test`,
  `--desktop`, `--picker-test`, `--agent-run`, `--live-run`): a movement counts as a takeover and stops the test.
- **The real system volume is never changed**: no mode touches the mixer; voice audio goes to an in-memory sink.
- **API keys** only through the app (encrypted preferences) or the environment (`GEMINI_API_KEY`); never on the command line
  or in the log (the modes print only events, sizes and times). The isolated modes use fake keys.
- **Diagnostics never approve** a real model action: every review is declined (only a person approves).
- **Temporary files**: run with `TEMP`/`TMP` pointing to `obj/tmp`; the temporary preferences and the recordings use the temporary
  folder.
- Captures and logs go to `obj/` (`obj/ui-004`, `obj/ui-005`, `obj/ui-006`, `obj/live-run`, `obj/*.png`).

## Files

| File | Contents |
|---|---|
| `Program.cs` | Entry point: mode list, choice by flag, `--uia` and `--fixture`, usage with exit code 2 |
| `TestMode.cs` | The `TestMode` (isolation, arguments, exit code, report) and `BarMode` (modes inside the bar) bases |
| `TestPilot.cs` | The bar under test: members with the old names over the services (Connection, Voice, Agent, Conversation, Actions) |
| `TestFailureException.cs` | Exception of a failed check |
| `GlobalUsings.cs` | `using static` of `Win32`, `DesktopWindows` and `CapsuleBar` |
| `Modes/BarModes.cs` | Interface modes (bar, Settings, theme, audit, recording, guide, tray, `--ui`, `--overlay-test`) |
| `Modes/DesktopModes.cs` | Real desktop modes (apps, Chrome, Paint, Calculator, agent, live conversation, close, profiles, request, voice, `--desktop`) |
| `Modes/ToolModes.cs` | Diagnostic tools (`--models`, `--vision-probe`, `--voice-test`, `--subscription-test`, `--codex-account`, `--cloud-measure`, `--gemini-test`) |
| `Modes/VoiceModes.cs` | Voice modes without showing the bar (`--mock`, `--check`, `--wake`) |
| `AgentRunTests.cs` | `TestAgentRun` (`--agent-run`) and the Paint sandbox view |
| `AgentUiTests.cs` | `TestAgent` (`--agent-test`) including task pause, gateway change, resume and completion |
| `AppsTests.cs` | `TestApps` (`--apps`, `--chrome`) |
| `AskAppTests.cs` | `TestAskApp` (`--ask-test`) |
| `BarUiTests.cs` | `TestBar` (`--bar-test`) |
| `CloseAppTests.cs` | `TestCloseApp` (`--close-test`) |
| `ConversationUiTests.cs` | The live conversation checks of `--live-test` |
| `DesktopTests.cs` | `TestOverlay`, `TestReview`, `TestTray`, `TestDesktop`, `Fixture`, `ForceForeground`, `ProposeModel` |
| `GuideTests.cs` | `TestGuide` (`--guide-test`) |
| `LiveRunTests.cs` | `TestLiveRun` (`--live-run`), synthetic voice and the observed socket |
| `LiveUiTests.cs` | `TestLive` (`--live-test`), fake live client and counting Codex |
| `PaintTests.cs` | `PaintSession` and the Paint helpers; `TestPaintDrag`, `TestWindow`, `TestHints` |
| `PickerTests.cs` | `TestPicker` (`--picker-test`) |
| `WritingTests.cs` | `--writing-test` simula uma resposta pela barra e verifica fechamento, troca de turno, confirmação e Esc. Durante a prévia usa WindowFromPoint para conferir a proteção, o espaço livre e o X. O modo --cursor-test verifica os alvos das duas etapas durante uma transição. |
| `Modes/WritingMode.cs` | `--writing-live` usa ChatGPT real com uma tela sintética e verifica se o quadro fica visível antes do último fragmento. Acrescente `--drawing` para gerar uma ilustração em etapas e exportar obj/drawing-live.json. Use `--writing-live --interactive` para testar duas rodadas na mesma janela com cliques simulados em Outra rodada e Concluir e uma única captura sintética. Os menus ficam em obj/interactive-round-0.json e obj/interactive-round-1.json. `--motion-demo --trip --verify-motion` testa o clique na reprodução local. `--pen-demo --lighthouse --export-frames` reproduz o exemplo em docs/farol.json. |
| `BoardVoiceTests.cs` | `--board-voice` usa voz sintética pt-BR do Windows e Whisper local para testar opções, alvos, jogos e clique durante a transcrição. Dispensa microfone. |
| `RealtimeUiTests.cs` | `TestRealtime` (`--realtime-test`) |
| `RecordTests.cs` | `TestRecord` (`--record-test`) |
| `RegressionTests.cs` | `TestRegression` (`--state-regression`) |
| `SettingsNavTests.cs` | `TestSettingsNav` (`--settings-nav`) |
| `SettingsUiTests.cs` | `TestSettings` (`--settings-test`) |
| `ThemeTests.cs` | `TestTheme` (`--theme-test`) |
| `UiAuditTests.cs` | `TestUiAudit` (`--ui-audit`) |
| `UiShots.cs` | Interface captures (`SnapBar`, `SnapWindow`) and bar states for `--theme-test` and `--ui-audit` |
| `VoiceAppTests.cs` | `TestVoiceApp` (`--voice-app`) |
| `VoiceChoiceTests.cs` | `TestVoiceChoice` (`--voice-choice`) |
| `Tools/CloudTools.cs` | `Scenarios.CloudMeasure` (`--cloud-measure`) and `Scenarios.GeminiSmoke` (`--gemini-test`) |
| `Tools/ModelList.cs` | `Scenarios.ModelList` (`--models`) |
| `Tools/SubscriptionLiveTests.cs` | `Scenarios.SubscriptionLive` (`--subscription-test`) |
| `Tools/SubscriptionVoiceTests.cs` | `Scenarios.SubscriptionVoice` (`--voice-test`) |
| `Tools/VisionProbe.cs` | `Scenarios.VisionProbe` (`--vision-probe`) |

Scripts (not `.cs`): `synth.ps1` makes `obj/voice.wav` ("Piloto, abra a calculadora.") and `wake.ps1` makes
`obj/wake.wav` ("Piloto."), both with the Windows pt-BR voice; run them from the repository root.

### Escolha interativa com modelo real

O modo --choice-live usa a assinatura configurada e uma tela sintética. Pede três planetas ao modelo, simula a seleção de uma alternativa e verifica se a resposta menciona a escolha. Consome uma chamada inicial e a continuação do modelo. O modo --cursor-test exercita os cliques nativos dos jogos sem chamar o modelo.

### Desenho interativo gerado pelo modelo

O modo --interaction-live usa a assinatura configurada, uma imagem sintética de 1440 × 900 e duas seleções aleatórias simuladas. O modelo precisa criar duas cenas distintas de uma aventura, preservar marcas da primeira na segunda e lembrar ambos os nomes ao responder. O teste usa a primeira imagem renderizada como tela sintética no segundo turno. As cenas ficam em obj/interaction-0.json e obj/interaction-1.json. A imagem obj/interaction-1-start.png mostra os elementos preservados antes do primeiro traço novo. As renderizações sem a camada de entrada ficam em obj/interaction-0.png e obj/interaction-1.png. O modo --cursor-test verifica separadamente as janelas reais, clique, troca local, arraste, passagem do mouse fora das regiões, seleção por nome, destaque entre turnos, fechamento e cancelamento.

### Edição de quadros

O modo --cursor-test verifica seleção, edição, arraste, reabertura, isolamento entre dois quadros e rejeição de uma versão antiga. O modo --ink-live --edit usa o modelo configurado na assinatura para identificar qual das duas bolinhas vermelhas retirar de uma cena sintética. Só aceita a alteração no desenho virtual e confere a identidade da forma preservada. O modelo vê uma imagem gerada em memória, sem acesso a janelas reais nesse teste.

### Entrada de desenho livre

--motion-demo --sketch abre a cena local docs/desenhe.json. --cursor-test exercita duas pinceladas na janela nativa, desfazer, limpar, envio vazio, envio por clique e cancelamento pelo X. --interaction-live --sketch usa uma assinatura configurada e uma imagem sintética em branco para pedir ao modelo uma área de desenho e conferir o reconhecimento de um triângulo simulado. O modelo recebe os pontos sem identificar a figura no pedido. A cena gerada fica em obj/sketch-live.json.

### Alvos de física

--motion-demo --gravity abre docs/gravidade.json. --cursor-test confere se o identificador da janela e o movimento da bola persistem enquanto a caneta escreve a mudança de gravidade. --motion-live --gravity pede duas etapas ao modelo em uma tela sintética e usa MotionWorld para conferir as velocidades e a continuidade. Salva a resposta estruturada em obj/gravity-live.json.

--motion-demo --zones abre docs/alvos.json. Adicione --verify-motion para encerrar depois de 30 atualizações. --cursor-test verifica duas rodadas com solturas, pontuação e retorno do evento. --motion-live --zones usa a assinatura configurada e uma tela sintética para pedir ao modelo dois alvos com valores diferentes, simular uma soltura em um deles e conferir a resposta numérica. O JSON gerado fica em obj/zones-live.json.

### Campo em segundo plano

--cursor-test usa dois processos --fixture. O auxiliar --user-field registra perdas de foco. O teste revisa set_value numa janela visível em segundo plano, verifica a recusa de teclas globais para o destino errado e cobre o campo entre proposta e aprovação para garantir que ele não seja alterado. O método não requer uma conta de modelo.

### Desenho e movimento

O modo --motion-demo reproduz docs/movimento.json com o mesmo fluxo de abertura da aplicação. Com --verify-motion, a execução escolhe Concluir depois de 30 atualizações da física. O modo --cursor-test verifica o bloqueio de entrada durante a abertura, a estabilidade do X, o cancelamento antes da primeira atualização, arraste e soltura. O modo --pen-demo --export-motion gera uma prévia em obj/motion-frames a 30 quadros por segundo, seguida por quatro segundos de simulação. Essa exportação usa um fundo liso e não captura a tela.

Depois de --interaction-live, execute --pen-demo --export-interaction para exportar as duas cenas da última partida a 30 quadros por segundo em obj/adventure-frames. O vídeo reproduz as marcas do modelo com uma pausa fixa entre etapas. O tempo de resposta da rede, o ponteiro do usuário, o X e a camada de clique ficam fora da exportação.

### Arraste de peças

O modo --interaction-live --drag usa a assinatura configurada e uma tela sintética de 1440 × 900. Pede uma estrela em várias partes e dois planetas. A escolha do destino é aleatória. O teste verifica se o grupo muda de posição e se o modelo reconhece o destino. Os arquivos obj/drag-live.json e obj/drag-live.png mostram a cena e o resultado.

O modo --motion-demo --drag abre docs/arraste.json, uma versão local com etapas adicionais. Acrescente --verify-drag para simular duas solturas nas próprias janelas do teste, verificar o desenho e a disponibilidade dos controles em cada etapa e sair. O modo --cursor-test verifica separadamente a posição da peça antes de soltar, a captura perdida e a entrega do evento.

### Localização visual

O modo --cursor-test --pixel-only executa apenas a prova de localização visual. Uma janela auxiliar desenha Atlas.pdf em pixels, sem expor o nome em controle de acessibilidade. O teste pede “Atlas ponto pdf” pela barra, verifica a seta, move a janela e substitui o texto. A seta deve acompanhar o deslocamento, manter o mouse físico no lugar e desaparecer quando a legenda for substituída. Esse caso integra --cursor-test.

### Traço incremental

Use `--writing-live --stroke` para testar uma linha única com o modelo real e uma imagem sintética. O teste exige visibilidade durante a geração e mais de uma atualização com crescimento da quantidade de pontos. A saída fica em obj/stroke-live.json. Para a reprodução local use `--pen-demo --stroke --verify-pen` ou `--pen-demo --stroke --export-writing` para gerar os quadros em obj/stroke-frames.

### Escolhas que dependem do turno anterior

Use `--writing-live --adaptive` para testar duas escolhas com o modelo real sobre imagem sintética. O teste exige duas cenas geradas em turnos separados, três alvos em cada uma, título com a escolha inicial e resultado com a segunda escolha. A entrada usa cliques na janela de teste. Use `--pen-demo --export-interaction --adaptive` para reproduzir as duas cenas a partir de obj/adaptive-0.json e obj/adaptive-1.json. A reprodução usa as cenas completas e o relógio local, sem os intervalos de rede.

### Pontuação entre cenas

Use `--writing-live --score` com o modelo real e uma imagem sintética. O teste exige três cenas separadas, faz cliques nos alvos de 1, 2 e 3 pontos e verifica o placar visível antes e após a escolha e no resultado. A saída fica em obj/score-0.json a obj/score-2.json. Use `--motion-demo --scored --verify-motion` para o teste local de docs/tesouros.json.

### Partida salva

Execute `--writing-live --score` e após a conclusão execute `--writing-live --score --resume-score` em outro processo. O primeiro grava obj/score-test.pilotopartida antes do segundo clique. O segundo usa o ChatGPT real e exige zero capturas. Use somente o arquivo sintético do ensaio. O teste isolado `--writing-test` cobre a retomada pelo driver offline e com conexão simulada.

### Velocidade da caneta

Use `--writing-live --pace` para solicitar ao ChatGPT duas estrelas em ritmos diferentes sobre uma imagem sintética. A verificação exige velocidades abaixo e acima de 1, nessa ordem. O resultado fica em obj/pace-live.json. Use `--pen-demo --pace --export-frames` para reproduzir docs/ritmo.json em obj/pace-frames.

### Legenda parcial

Use `--writing-live --caption` para verificar a geração de uma única legenda com o modelo real e uma imagem sintética. O arquivo fica em obj/caption-live.json. Use `--pen-demo --caption --verify-pen` para reprodução local de docs/poema.json e `--pen-demo --caption --export-writing` para exportar os quadros.

### Isolated browser input

Run `Piloto.DesktopTests.exe --cursor-test --web-field-only` with Chrome or Edge installed. Set `PILOTO_BROWSER` to the full executable path to choose a browser. Keep the desktop unlocked and avoid switching windows during the focus assertions. This opens a temporary visible browser fixture, a user text field and a separate headless browser on a local HTML file. It checks private clicks and insertion, a focus redirect, password exclusion and an ambiguous selector. No existing browser profile is used.

### Concurrent physical pointer movement

The standard `--cursor-test --field-only` checks that the physical mouse stays at its original position. For a separate interactive run, add `--moving-pointer` and move the mouse without clicking during the private editing steps. This requires at least two changes of physical mouse position, checks the virtual click destination separately, and verifies both text fields and keyboard focus. The harness never moves the physical mouse to manufacture a passing result.

### Hover and pointer routing

Run `--cursor-test --hover-only` with the physical pointer still. Two test processes receive separate mouse messages while a model move runs. The fixture covers the target, moves its client area, and verifies that a fresh click works after the rejected gestures. A held drag crosses into the other window and releases on its original surface.

### Contagem regressiva

Use `--cursor-test --timer-only` para o teste local e `--writing-live --timed` para enviar ao modelo uma imagem sintética de 1440 × 900 com o pedido de um desafio de reação. O teste real não clica no botão de reação. Aguarda a expiração e confere a resposta do modelo antes de clicar em Concluir. A cena gerada fica em `obj/timed-live.json`.

### Sorteio local

`--cursor-test --timer-only` joga as três rodadas do exemplo de memória. `--writing-live --deal` envia uma única imagem sintética ao modelo e solicita três cartas em cenas locais. Verifica a prévia, três resultados diferentes, o encerramento e a resposta da conversa. A cena fica em `obj/deal-live.json`.

O teste `--board-voice` também verifica três botões declarados fora da ordem visual, selecionados por posição e nome. Uma opção ausente deve manter a pergunta aberta antes da próxima resposta. Requer uma voz instalada em pt-BR e o modelo Whisper local. O áudio é sintético e o cliente é simulado.

Em `--cursor-test --field-only --multiline`, o campo do agente aceita várias linhas. O teste envia texto separado por LF, seleciona a segunda linha com Seta para cima, Home e Shift+End e confere o texto completo após a troca. A janela de entrada do usuário deve permanecer em primeiro plano.

Use `--cursor-test --two-fields` para testar dois campos Edit na mesma janela. Um recebe texto durante a execução de um clique, End e digitação no outro. Mudar o foco durante um movimento deve invalidar o clique pendente e impedir a escrita privada no campo que passou a receber entrada do usuário.

O mesmo teste executa um clique em um campo focado e envia uma ação de digitação em outra chamada de modelo simulada. Ele alterna o foco entre dois campos e depois entre dois processos, verifica se a seleção alterada impede a transferência para o cursor privado e confirma que um novo pedido esquece o destino.

### Continuous controls

`--motion-live --drive` sends a synthetic frame to the configured model, checks the opposing accelerations and writes the scene to `obj/drive-live.json`. The offline test `--cursor-test --drive-only` plays `docs/impulso.json` with mouse messages and a text reply. Use `--motion-demo --drive` to play manually.

Use `--cursor-test --flight-only` for the black cursor's position, arrival, press, direct drag tracking, label sizing, capture exclusion and reuse. Keep the physical mouse still. The unit tests in `CursorOverlayTests` also compare paths at equal elapsed time, reduced motion and the pixels of the trail and offset ring.

### Recuperação entre processos

Gere um identificador com `$id = [guid]::NewGuid()`. Execute o teste de desktop com `--cursor-test --recovery-id=$id` e, após o término, execute de novo com `--cursor-test --recovery-id=$id --resume-turn`. O primeiro processo fecha com uma escolha pendente. O segundo verifica o conteúdo gravado, o encerramento, o X, a pausa manual e o menu de retomada. Os arquivos ficam em um diretório temporário isolado por esse identificador.

### Task recovery and private editing

- `--resume-live` uses the real ChatGPT subscription with synthetic frames and simulated actions. It checks a fresh preview code after one click, then checks that an uncertain previous result prompts a question with no click.
- `--cursor-test --field-only --multiline` checks a private newline, space and extended selection while another process retains focus. Omit `--multiline` to check rejection of Enter on a single-line input.
- `--cursor-test --rich-field` checks a WinForms RichTextBox in a separate process, partial formatting preservation, changes of the same length during review, RTF rejection and plain multiline replacement.
- `--cursor-test --input-only` checks native text entry and explicit submission, verifies that drafts stay out of saved turns, and checks cancellation and movement.
- `--writing-live --input` uses the real subscription with a synthetic screen. The model creates an input activity, the test submits a random number through its native field and checks the streamed result.
- `--writing-live --form` requests a two-field challenge from the real model, fills both native inputs with random values and checks the result. It writes a synthetic composite to `obj/form-live.png`. The local `--cursor-test --input-only` also checks Tab order and paired answers when the JSON order differs from the displayed order.
