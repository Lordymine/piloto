# Security policy

Piloto operates your computer (clicks, keyboard, windows, volume) based on text and voice requests sent to AI models,
and it stores API keys. A security problem here can have a real effect on its users' machines. Thank you for reporting
responsibly.

## Supported versions

Piloto is in **alpha** (`0.0.x`). Only the latest version published on
[Releases](https://github.com/Lordymine/piloto/releases) receives security fixes; the installed app updates itself
through "Check for Updates".

| Version | Supported |
|---|---|
| `0.0.x` (alpha), the latest | Yes |
| Earlier `0.0.x` | No: update to the latest |

## Reporting a vulnerability

**Never open a public issue, discussion or pull request describing the flaw.**

Use GitHub's private channel (Private Vulnerability Reporting):

<https://github.com/Lordymine/piloto/security/advisories/new>

Include, if you can:
- the Piloto version (Settings › General) and the Windows version;
- the connection (provider) and the options involved (agent mode, action confirmation, live conversation…);
- the steps to reproduce and the impact you observed or expect;
- a minimal proof of concept, if you have one.

**Do not send API keys, passwords, tokens or personal data** (yours or anyone else's), nor `preferences.json`. If you
need to share the diagnostic log (`%LOCALAPPDATA%\SkydiveWindows\logs`), review it first: it records the requests typed
into the bar and screen crops on "target changed" events.

## What to expect

| Stage | Timeline |
|---|---|
| Acknowledgment of receipt | within 5 business days |
| Initial assessment (accepted, needs more information, or out of scope) | within 10 business days |
| Fix for a confirmed flaw | depends on severity; critical and high issues take priority over any other change |

Piloto is maintained by one person: these timelines are in good faith, not a contract. You will be kept informed of
progress through the advisory itself. Once the fix is released, the advisory is published with credit to the reporter,
if you wish.

## Scope

In scope, for example:
- **API keys:** reading or leaking the DPAPI-encrypted keys in `preferences.json`, a key saved in plain text, a key
  showing up in a log, an error message, on screen or in traffic to a destination other than its provider.
- **Executing actions on the PC:** a model, a web page or text on screen getting Piloto to perform actions the user did
  not ask for or approve (prompt injection with a real effect), bypassing the test sandbox, opening URLs or paths the
  app should refuse.
- **Action guard:** bypassing action confirmation when it is on, the target check before a click, taking back control
  with the mouse or keyboard, or Esc/Stop.
- **Privacy:** audio, screen images or control names sent without the corresponding consent, or sensitive data
  (transcribed speech, model responses, text typed by the agent) written to the log.
- **Installation and updates:** the updater accepting a package that does not come from this repository's releases, or
  the installer writing outside the user profile.

Out of scope:
- flaws in the providers themselves (OpenAI, Google, Groq, OpenRouter, Vercel, Ollama…) or in the Codex CLI;
- what someone with access to your Windows account can already do (DPAPI protects per user, not against the user
  themselves);
- the SmartScreen warning about the unsigned installer;
- actions the user approved, or requested with action confirmation turned off;
- problems that require disabling Windows protections.

Not sure whether something is in scope? Report it through the private channel anyway.
