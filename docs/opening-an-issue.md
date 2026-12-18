# Opening an issue

Issues are for bugs, ideas and questions about Piloto. This guide shows what to include so the issue can be resolved
quickly, and what to **never** include.

> **A security flaw is not an issue.** If you found a way to read keys, make Piloto act without permission, bypass
> action confirmation or something similar, use the private channel:
> <https://github.com/Lordymine/piloto/security/advisories/new> (see [`SECURITY.md`](../SECURITY.md)).

## 1. Before opening

- Update to the latest version (tray › *Check for Updates…*) and see whether the problem persists.
- Search the open and closed [issues](https://github.com/Lordymine/piloto/issues?q=is%3Aissue). If it already exists,
  leave a 👍 and add only what is new (your version, your provider, a different step).
- Check the [README](../README.md) (First run, Privacy) for setup questions.

## 2. Pick the form

Under **Issues › New issue** there are three forms (blank issues are disabled):

| Form | When to use it | Labels |
|---|---|---|
| **Report a problem** | Something does not work as it should | `bug`, `triage` |
| **Suggest an improvement** | A new feature or a change to an existing one | `enhancement`, `triage` |
| **Ask a question** | How to use, configure or contribute | `question`, `triage` |

`triage` is removed when the maintainer classifies the issue.

## 3. Title

Short and specific, saying what happens and where:

- Good: `[Bug]: "set Spotify volume to 20" changes the master volume`
- Good: `[Bug]: bar does not come back with Ctrl + Space after the PC sleeps`
- Bad: `[Bug]: doesn't work`, `[Bug]: help!!`

## 4. Description (problem report)

The form asks for the following, and every field matters:

- **Piloto version:** in Settings › General ("Piloto 0.0.1-alpha"). From source, the commit (`git log -1 --oneline`).
- **Windows version:** press the Windows key and type `winver`.
- **How it was installed:** installer, Portable.zip or source.
- **Connection and transcription:** the provider in Settings › Connection and how voice is transcribed. Do not share
  the key.
- **Steps to reproduce:** numbered, starting from opening the app. Include the exact request (typed or spoken) if it is
  not private; if it is, replace it with an equivalent one that also reproduces the problem.
- **Expected vs. actual:** what should have happened and what happened, with the bar message copied as text.
- **How often:** always, sometimes (how many times out of how many), only once.

## 5. Screenshots and video

They help a lot, especially with interface problems. Before attaching:

- crop to the bar, the review card or the Piloto window only;
- check that no e-mails, names, conversations, browser tabs, documents, keys or notifications show;
- blur anything private. If in doubt, do not attach it and describe it in text.

## 6. The diagnostic log

Piloto writes a local log, deleted after 7 days:

- **Where:** `%LOCALAPPDATA%\SkydiveWindows\logs\piloto-YYYYMMDD.log` (one per day). Settings › Permissions ›
  **Open folder** (Portuguese: "Abrir pasta") opens the folder. Next to it are PNGs with screen crops from "target
  changed" events.
- **What it contains:** the requests typed into the bar, the steps carried out, the voice provider used, timings, HTTP
  status codes and the reason for each stop.
- **What it does not contain:** API keys, model responses, transcribed speech, the text the agent typed (only lengths).

To attach it: open the file for the day, copy **only the lines around the time of the problem**, review them and replace
anything private (a request with a person's name, an address, a personal matter) with `[removed]`, then paste them into
the log field. Do not attach the crop PNGs without looking at each one.

**Never paste** API keys (`sk-…`, `AIza…`, `gsk_…` and so on), tokens, passwords, `preferences.json` (even with the keys
encrypted), environment variables, or personal data about you or anyone else. If you pasted something by accident, edit
the issue to remove it **and revoke the key at the provider**: GitHub's edit history keeps the old text.

## 7. Ideas and questions

- **Idea:** start with the problem ("when I ask for X, I have to do Y by hand"), then the proposal. For large changes,
  the approach is agreed in the issue before any code.
- **Question:** say what you already tried and what you expected. If the answer becomes documentation, the issue becomes
  a `docs` PR.

## 8. After opening

- Keep an eye on the maintainer's questions; with no reply in 30 days, the issue may be closed (it can be reopened).
- If you are going to fix it yourself, say so in the issue and follow
  [`opening-a-pull-request.md`](opening-a-pull-request.md).
