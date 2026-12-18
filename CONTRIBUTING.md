# Contributing to Piloto

Thanks for your interest! This guide applies to any change: code, tests, documentation or CI. To find your way around,
start with [`docs/architecture.md`](docs/architecture.md) and the `README.md` in the folder you are going to change.
Taking part in the project means following the [Code of Conduct](CODE_OF_CONDUCT.md). Security flaws do **not** go in
an issue or a PR: see [`SECURITY.md`](SECURITY.md).

Step-by-step guides: [opening an issue](docs/opening-an-issue.md) and
[opening a pull request](docs/opening-a-pull-request.md). Roles, `master` branch rules and required checks:
[`docs/governance.md`](docs/governance.md).

## Workflow at a glance

1. **Issue first** for anything non-trivial; for a large change, agree on the approach in the issue before coding (see
   [Planning](#planning)).
2. **Fork** (without write access) or **branch** in the repository, from an up-to-date `master`.
3. **Branch with a standard name:** `<type>/<subject-with-hyphens>`, with the types `feat/…`, `fix/…`, `docs/…`,
   `refactor/…`, `chore/…`, `test/…` (also `ci/…` and `perf/…`). E.g. `fix/voice-groq-429`, `docs/installer-guide`.
4. **Commits** in [Conventional Commits](#commits-conventional-commits).
5. **Everything green on your machine** ([Before the PR](#before-the-pr-run-everything-locally)).
6. **Pull request to `master`** with the template filled in and a Conventional Commits title.
7. **Green CI:** the `build-test`, `pr-title` and `codeql` checks.
8. **Maintainer review** (code owner, `@Lordymine`): reply and fix with new commits on the same branch.
9. **Squash merge** by the maintainer: the PR becomes one commit on `master`, with the PR title as the message.

## The `master` branch is protected

Nobody pushes directly to `master`, not even the maintainer. The GitHub ruleset requires:

- **a pull request**, with **1 approval from the code owner** (`.github/CODEOWNERS`: `* @Lordymine`); a new push
  dismisses the previous approval;
- **required checks** green (`build-test`, `pr-title`, `codeql`) and the branch up to date with `master`;
- **linear history** (squash merge only);
- **no force push** and **no deletion** of `master`;
- the administrator can only bypass the rules **through a pull request**.

Details and what is configured on GitHub: [`docs/governance.md`](docs/governance.md).

## Environment

| What | Version / where | Why |
|---|---|---|
| Windows 10 or 11, x64 | — | The app uses WinForms, UI Automation, Core Audio and DPAPI |
| .NET SDK | 10.0.404 or newer in the same band (`global.json`, `rollForward=latestFeature`) | Build and tests |
| Git | any recent version | — |
| OCR model | `models/tessdata/eng.traineddata` | OCR-based pointing and its test; downloaded by `tools/Get-Tessdata.ps1` |
| Local Whisper (optional) | `models/base.bin` | Local voice: whisper.cpp's `ggml-base.bin` |
| FFmpeg (optional) | on `PATH` | Screen recording |
| Codex CLI (optional) | `%LOCALAPPDATA%\Programs\OpenAI\Codex\bin` | The "ChatGPT via Codex" connection |

To download the OCR model (once; it is the official `eng.traineddata` from
[tesseract-ocr/tessdata](https://github.com/tesseract-ocr/tessdata) 4.1.0, with the SHA-256 checked by the script):

```powershell
pwsh -NoProfile -File tools/Get-Tessdata.ps1
```

Nothing in `models/`, `bin/` or `obj/` goes into git. Temporary working files live in `obj/`.

## Build

```powershell
dotnet build Piloto.sln                                   # app and tests, Debug
dotnet build src/Piloto/Piloto.csproj -c Release          # the app that Start.cmd opens (bin/Release/…)
```

The build has **zero warnings**: `TreatWarningsAsErrors` is on in `Directory.Build.props`, with the .NET analyzers
(`AnalysisMode=Recommended`, `EnforceCodeStyleInBuild`) and `CS1591` (public member without `///`) as a warning. A new
warning breaks the build. Suppressions only with `[SuppressMessage(..., Justification = "...")]` or, in the tests, in
`.editorconfig` with the reason written down.

If the app is running, the `bin/Release` build fails because `Piloto.exe` is in use. To keep the app open, build into
another folder: `dotnet build src/Piloto/Piloto.csproj -o bin/Agent/net10.0-windows`.

## Tests

Details in [`docs/testing.md`](docs/testing.md). In short:

```powershell
dotnet test                                   # tests/Piloto.Tests: scenarios, rules, clients against fake servers
bin/DesktopTests/net10.0-windows/Piloto.DesktopTests.exe --bar-test | Out-Host   # one desktop mode (drives the screen)
```

Rules that always apply (details in `docs/testing.md`): **never** use Notepad as a target; Paint closes without saving;
keep the mouse still during real desktop modes; the real volume is never changed; `TEMP`/`TMP` in `obj/tmp`; keys only
through the app (DPAPI) or an environment variable.

## Before the PR: run everything locally

```powershell
$env:TEMP = "$PWD\obj\tmp"; $env:TMP = $env:TEMP
dotnet build Piloto.sln                 # 0 warnings, 0 errors
dotnet test                             # 0 failures
```

Then run the desktop modes for the area you changed (`bin/DesktopTests/net10.0-windows/Piloto.DesktopTests.exe <mode>`,
one per run, each one printing `[--flag] OK · exit 0 · X s`). A mode that stops with "You took control" was interrupted
by mouse or keyboard movement: leave the machine alone and run it again.

| Area changed | Desktop modes |
|---|---|
| Bar, interface, themes (`App/`, `Bar/`, `Ui/`) | `--bar-test --theme-test --tray-test --overlay-test --ui --ui-audit` |
| Settings and guide (`Settings/`) | `--settings-test --settings-nav --guide-test --voice-choice --ui-audit` |
| Voice and transcription (`Voice/`) | `--voice-choice --mock` and, with `models/base.bin`, `--check --wake` |
| Live conversation (`Conversation/`) | `--live-test --settings-test --ui-audit` |
| Connections and models (`Connection/`, `Models/`) | `--realtime-test --live-test --mock --settings-test` |
| Agent, actions and guard (`Agent/`, `Actions/`) | `--agent-test --review-test --paint-drag --window-test --hints-test --desktop` **and** the Paint acceptance run: `--agent-run --sandbox paint --via-bar "…"` |
| Apps, volume, recording (`Desktop/`) | `--apps --desktop --record-test` |
| Updates and installer (`Infrastructure/*Update*`, `Installation.cs`, `Program.cs`, `tools/Release.ps1`) | `--tray-test --settings-test` and the installer test (in [Publishing a version](#publishing-a-version)) |
| Documentation or CI only | No modes; build and `dotnet test` are still required |

If in doubt, run the full suite from `docs/testing.md` ("The full suite"). Modes that use a real account or key
(`--agent-run`, `--live-run`, `--ask-test`…) only when the change touches that path.

## Planning

Plan however you like. For a large change (new feature, change of default behavior, folder reorganization), open an
issue first and agree on the approach with the maintainer: that avoids work that will not be accepted. In the PR,
explain what changes, why, and how it was tested. Small fixes, documentation and maintenance can go straight to a PR.

Changed a behavior? Update or add the tests in `tests/Piloto.Tests` in the same PR.

## Style

- `.editorconfig` rules: 4 spaces, UTF-8, private fields in camelCase with no prefix, file-scoped namespaces,
  `Piloto.<Area>` matching the folder.
- Limits: **method ≤ 60 lines** (target 40), **file ≤ 400 lines**, **line ≤ 140 characters**. Exceptions only with a
  written reason (listed in `docs/style-exceptions.md`).
- Inheritance only where two or more classes really share code; a contract with no shared code is an interface. Every
  base class is `abstract` and its `///` says what the derived class implements.
- `///` on every non-private type and member, in English: what it does, who calls it, side effects, and the thread when
  it matters. No "Gets the X".
- Every folder in `src/Piloto` has a `README.md` (what it does, what it depends on, who uses it, files). A new file goes
  into the table in its folder's README.
- Text the user sees is localized: the key is the English text, and the Portuguese (Brazil) translation lives in
  `src/Piloto/Resources/i18n.pt.json` (Korean and Chinese in `i18n.json`). Text the model reads (prompts, tool
  descriptions) is in English.
- Security: API keys only in DPAPI (through the app) or in an environment variable; never in a log, test or commit.

After changing dependencies between files, regenerate the graph:
`pwsh -NoProfile -File tools/DepGraph.ps1` (updates `docs/dependency-graph.mmd`).

## Commits: Conventional Commits

Messages follow [Conventional Commits 1.0](https://www.conventionalcommits.org/en/v1.0.0/), in English:

```
<type>(<optional scope>)<! if breaking>: <short description, starting in lowercase>

<optional body: the why, what is left out>

<optional footer: BREAKING CHANGE: …, Refs #123>
```

| Type | When |
|---|---|
| `feat` | New feature for app users |
| `fix` | Bug fix |
| `docs` | Documentation only |
| `refactor` | Reorganization without changing behavior |
| `test` | Tests only |
| `perf` | Performance |
| `ci` | GitHub workflows and automation |
| `chore` | Build, dependencies, version, maintenance |

Suggested scopes (optional): the app area, such as `agent`, `actions`, `guard`, `voice`, `conversation`, `connection`,
`bar`, `settings`, `volume`, `update`, `installer`, `tests`, `deps`.

Breaking changes (preferences no longer read, a removed action, a different default behavior): `!` after the
type/scope **and** a `BREAKING CHANGE: <what changes and what to do>` footer.

| Right | Wrong | Problem |
|---|---|---|
| `fix(voice): resume Groq transcription after a 429` | `fixes groq` | No type |
| `feat(agent): zoom action in agent mode` | `feat: Add zoom` | Description starts in uppercase |
| `docs: installer testing guide` | `docs(): guide` | Empty scope |
| `refactor(actions): move the volume handler to its own file` | `refactor: several things` | Vague; one subject per commit |
| `feat(connection)!: remove MiniCPM` + `BREAKING CHANGE: …` | `feat: remove MiniCPM` | Breaking change without `!`/footer |
| `chore(deps): bump Velopack to 1.2.170` | `[chore] bump` | Old format |

Because merges into `master` are squashed, **the PR title is what becomes the commit**, and it is what the `pr-title`
check validates. Commits from the history before 0.0.1-alpha use the old `[type] description` format; do not rewrite
them.

Never commit `preferences.json`, `.env`, keys, personal logs or files from `models/`.

## CHANGELOG

[`CHANGELOG.md`](CHANGELOG.md) follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Every change that app
users notice goes, in the same PR, into the **`## [Unreleased]`** section, under the right group (`### Added`,
`### Changed`, `### Fixed`, `### Removed`, `### Security`), as one line written for users, not for developers.
Refactoring, tests and CI with no visible effect are left out. On release, `[Unreleased]` becomes the version's section.

## CI (GitHub Actions)

The workflows live in `.github/workflows/`. The check names are the ones the `master` ruleset requires:

| Workflow | When it runs | Job / check | What it does |
|---|---|---|---|
| `quality.yml` (Quality) | PR to `master`, push to `master` | `build-test` | .NET from `global.json`; `dotnet build Piloto.sln -warnaserror`; OCR model (`tools/Get-Tessdata.ps1`, hash checked, cached); `dotnet test`; results as an artifact |
| `commitlint.yml` (PR title) | PR to `master` (opened, edited, push) | `pr-title` | PR title in Conventional Commits |
| `codeql.yml` (CodeQL) | PR to `master`, push to `master`, every Monday | `codeql` | C# security analysis (manual build on `windows-latest`) |
| `release.yml` (Release) | `v*` tag | `release` | Build, tests, installer and GitHub release ([Publishing a version](#publishing-a-version)) |
| `dependabot.yml` | every Monday | — | `chore(deps): …` PRs for NuGet and GitHub Actions |

A new push to the same PR cancels the previous run. The `tests/Piloto.DesktopTests` modes do **not** run in CI: they
move the mouse, open Paint, touch the mixer and some use the user's account; they run on the machine of whoever changes
the code. CI uses no secrets other than the workflow's own `GITHUB_TOKEN` (`release.yml` asks for `contents: write`).

## Publishing a version

The installer is built with [Velopack](https://velopack.io): a `Piloto-win-Setup.exe` that installs into the user
profile (`%LOCALAPPDATA%\Piloto`) and updates the app from GitHub releases (including pre-releases). The version of the
`Velopack` NuGet package (in `src/Piloto/Piloto.csproj`) and that of the `vpk` tool must match.

1. Update `<Version>` in `Directory.Build.props` (SemVer; pre-releases with a suffix, e.g. `0.0.2-alpha`).
2. In `CHANGELOG.md`, move what is under `[Unreleased]` into a `## [X.Y.Z] - YYYY-MM-DD` section and update the
   comparison links at the end of the file. That section becomes the release notes.
3. Open a `chore: release X.Y.Z` PR with those two changes. After the merge, the maintainer tags the `master` commit:
   `git tag vX.Y.Z` and `git push origin vX.Y.Z`.
4. The **Release** workflow (`.github/workflows/release.yml`) checks that the tag matches the version in
   `Directory.Build.props`, runs the build and tests, builds the package (`tools/Release.ps1`) and creates the release as
   a pre-release with `vpk upload github`. The installed app then offers the new version under "Check for Updates".

To build the installer on your machine without publishing anything:

```powershell
dotnet tool install -g vpk --version 1.2.161     # once; same version as the Velopack package
pwsh -NoProfile -File tools/Release.ps1          # obj/publish -> Releases/
```

The script runs `dotnet publish` Release win-x64 self-contained **into a folder** (the Velopack default; not
single-file, because the app relaunches itself as a `--uia`/`--ocr` helper and loads Tesseract and Whisper native DLLs
next to the exe), adds the OCR model (`models/tessdata/eng.traineddata` → `tessdata/`), `LICENSE` and
`THIRD-PARTY-NOTICES.md`, checks that the Whisper model was **not** included, and runs `vpk pack`. The output goes to
`Releases/` (outside git): `Piloto-win-Setup.exe`, `Piloto-X.Y.Z-full.nupkg`, `Piloto-win-Portable.zip`, `RELEASES`,
`releases.win.json` and `assets.win.json`. To publish by hand, if needed:
`vpk upload github --repoUrl https://github.com/Lordymine/piloto --publish --pre --releaseName "Piloto X.Y.Z" --tag vX.Y.Z --token <token>`.

To test the installer without touching your own installation:
`Releases\Piloto-win-Setup.exe --silent --installto <folder under obj/>`, open `<folder>\Piloto.exe` and uninstall with
`<folder>\Update.exe --silent uninstall` (removes the folder and the shortcuts; `%LOCALAPPDATA%\SkydiveWindows` is left
intact).
