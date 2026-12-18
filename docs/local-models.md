# Local models

Piloto can work without sending your screen or voice to the cloud: the model that sees the screen and the Whisper model
that transcribes your speech run on your computer. This guide covers which local options exist, which ports Piloto looks
for them on, how to change those ports, and what to do about the most common error messages.

To choose, use **Settings › Connection › Help me choose**: the guide checks what is running (Ollama, Studio,
whisper-server, the built-in Whisper) and suggests a connection. The **Local setup guide ↗** button opens this page.

## What is available

| In Settings | What it is | Where Piloto looks | Port variable |
|---|---|---|---|
| **Ollama** | An Ollama vision model receives the screenshot and the request and returns the steps | `http://127.0.0.1:11434` | `PILOTO_OLLAMA_PORT` |
| **MonstarX Studio** | The vision model loaded in Studio, through Studio's local API | `http://127.0.0.1:8080` | `PILOTO_STUDIO_PORT` |
| **Local live** (MiniCPM-o 4.5, experimental) | Voice conversation with Studio's MiniCPM server; it only answers, it does not act | `http://127.0.0.1:9060` | `PILOTO_MINICPM_PORT` |
| whisper-server | The [whisper.cpp](https://github.com/ggml-org/whisper.cpp) server that transcribes your voice | `http://127.0.0.1:8178` | `PILOTO_WHISPER_PORT` |
| Built-in Whisper | The `base.bin` model that Piloto loads itself, with no server | A file on disk (see [Whisper](#whisper)) | — |

None of these connections needs an API key.

## Changing a port

Piloto only talks to `127.0.0.1`; only the port can change. To use a different one, set the `PILOTO_<SERVICE>_PORT`
variable (`PILOTO_OLLAMA_PORT`, `PILOTO_STUDIO_PORT`, `PILOTO_MINICPM_PORT`, `PILOTO_WHISPER_PORT`) **before starting
Piloto**, for example in PowerShell:

```powershell
[Environment]::SetEnvironmentVariable("PILOTO_OLLAMA_PORT", "11500", "User")
```

Then quit Piloto from the tray and start it again. The port must be a number from 1 to 65535 with no leading zero; with
an invalid value, Piloto does not connect and warns that the service's local port is invalid. Without the variable, the
default port from the table applies.

## Ollama

1. Install Ollama ([ollama.com](https://ollama.com)) and leave it running.
2. Download a model **with vision**. Piloto's default is `qwen3-vl:2b-instruct`:

   ```
   ollama pull qwen3-vl:2b-instruct
   ```

   The "Help me choose" guide prefers `qwen3-vl:2b-instruct`, then `qwen3-vl:4b-instruct`, when they are installed;
   any other local vision model also works.
3. In **Settings › Connection**, choose **Ollama**, click **Refresh** to list the installed models, pick one and save
   the connection.

What Piloto checks:
- The model must be installed and have the `vision` capability (Piloto asks Ollama before each round).
- Ollama cloud models are rejected: names containing `cloud` (such as `model:cloud`) or models that Ollama marks as
  remote. Also turn off Ollama's own cloud features.
- Each request sends the screenshot and the text, with temperature 0 and "thinking" turned off (thinking models would
  spend the response on reasoning). A round can take up to 120 s.

## MonstarX Studio

1. Install MonstarX Studio from the tool's official website.
2. Load a **vision model** in it and enable the **local API** on port 8080 (or on the port you set in
   `PILOTO_STUDIO_PORT`).
3. In **Settings › Connection**, choose **MonstarX Studio** and click **Refresh**: Piloto reads the loaded model.

Piloto uses the first model that Studio's API reports and checks, before each round, that it is still the same one. If
you switch models in Studio, refresh the connection in Settings.

## Local live (MiniCPM)

An experimental voice conversation connection with MiniCPM-o 4.5, served by MonstarX Studio's MiniCPM server, which only
accepts connections from the same computer. Start that server in Studio, on port 9060 by default, before listening.

- While listening, MiniCPM receives the microphone and one screen image per second, even in silence; the server writes
  temporary files on your computer.
- The responses are **captions only**: they never turn into clicks or keystrokes, and typed requests are not sent to the
  model. Typed built-in commands (such as "scroll down") keep working.
- MiniCPM detects the spoken language on its own; cloud transcription (Groq, Gemini) does not apply to this connection.
- Loading the model can take a while; after 90 s with no response, Piloto gives up ("MiniCPM took too long to load.").

## Whisper

With Ollama or Studio, your voice is transcribed on your computer, through one of these two paths.

**whisper-server** (from [whisper.cpp](https://github.com/ggml-org/whisper.cpp)), at `http://127.0.0.1:8178`. It does
the transcription when you click the microphone on an Ollama or Studio connection; it is also the first choice for
ChatGPT with "Use local Whisper for voice" turned on, and for the Vercel and "OpenAI-compatible API" gateways when cloud
transcription is off. Piloto checks that it is ready (`/health`) and sends each speech segment to `/inference`. See the
whisper.cpp documentation for how to build and start the server; use a multilingual model and port 8178 (or set
`PILOTO_WHISPER_PORT`).

**Built-in Whisper**: the `base.bin` file, which is whisper.cpp's `ggml-base.bin` saved under that name. Piloto looks for
it in:
- installed app: `%LOCALAPPDATA%\SkydiveWindows\models\base.bin`;
- running from source: `models\base.bin` at the repository root.

The installer does not include this file. When it exists, Piloto uses it for the wake word, as the last fallback for
cloud transcription and, for ChatGPT with local voice, when whisper-server does not respond. Use the multilingual model:
the old `base.en` only recognizes English. In a language that Whisper does not transcribe, the connection is text-only.

## What leaves your machine and what does not

- **Ollama, Studio, MiniCPM and whisper-server** receive screenshots and audio only on `127.0.0.1`, with no proxy and
  without following redirects. With these connections, nothing goes to the cloud through Piloto.
- **Cloud transcription (Groq, Gemini) is not used** with Ollama, Studio or MiniCPM; applying the guide's local
  suggestion turns Groq off.
- **Ollama cloud models are rejected** in local mode; Ollama's own cloud features are part of Ollama's configuration, so
  turn them off there.
- **ChatGPT with local Whisper:** the audio stays on your computer, but ChatGPT receives the transcribed text and the
  screenshots of the requests sent to the model.
- The diagnostic log (`%LOCALAPPDATA%\SkydiveWindows\logs`) stays on your computer and does not record transcribed
  speech or model responses.

## Common messages

The messages are shown in the app's interface language; the English text is below.

| Message | What to do |
|---|---|
| "Start Ollama and install &lt;model&gt; before sending a screenshot." | Open Ollama and run `ollama pull <model>`; check the port (`PILOTO_OLLAMA_PORT`) |
| "Start Ollama to list installed models." | Ollama did not respond on port 11434 (or yours); start it and click **Refresh** |
| "Install a local vision model in Ollama." | No local model is installed; run `ollama pull qwen3-vl:2b-instruct` |
| "Choose an installed Ollama model with vision support." | The selected model has no vision; pick another one |
| "Ollama cloud models are disabled in local mode." | Pick a model that runs on your computer |
| "Ollama returned &lt;code&gt;. Check your vision model and context length." (or "MonstarX Studio returned …") | The service rejected the request; check the model and the context length configured in it |
| "Load a vision model in MonstarX Studio and check its local API on http://127.0.0.1:8080." | Load a vision model in Studio and enable the local API |
| "This Studio model can’t see the screen. For Qwen4, choose 10 GB Memory Saver or turn it off." | The loaded model has no vision; follow the hint or load another model |
| "The Studio model changed. Refresh your connection in Settings." | Click **Refresh** in Settings › Connection and save |
| "Start whisper-server on http://127.0.0.1:8178 first. See the local setup guide." | Start whisper-server on that port, or install `base.bin` when the connection allows the built-in Whisper |
| "Start Studio’s loopback-only MiniCPM server on http://127.0.0.1:9060 first. See the local setup guide." | Start Studio's MiniCPM server |
| "MiniCPM connection failed. Check the local server." / "MiniCPM disconnected. Start listening again." | The MiniCPM server crashed or rejected the session; restart it and listen again |
| "Local Whisper disconnected. Restart whisper-server and try again." | whisper-server stopped midway; restart it |
| "Local speech recognition failed. Check whisper-server." | whisper-server returned an error; check the model loaded in it |
| "Whisper has no speech model for this language. Type a command or choose another connection." | Change the language or type |
| "The local model didn’t return valid JSON. Try a shorter request or a different model." | Small models sometimes break the format; shorten the request or use a larger model |
| "Voice needs a transcriber. Download Whisper in Settings or turn on Groq." | The wake word is on with no transcriber: install `base.bin` or turn on cloud transcription (where it is allowed) |
| A warning that a service's local port is invalid | The `PILOTO_<SERVICE>_PORT` variable is not a number from 1 to 65535; fix or delete it |
