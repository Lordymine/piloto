# Opening a pull request

A step-by-step guide to getting a change into `master`. The general rules are in [`CONTRIBUTING.md`](../CONTRIBUTING.md);
the protected-branch rules are in [`governance.md`](governance.md).

> **Never** put API keys, tokens, passwords, your `preferences.json`, personal logs or files from `models/` in commits,
> in the PR description, in comments or in screenshots.

## 1. Before you start

- Look for an issue on the subject. If there is none and the change is not trivial, open one (see
  [`opening-an-issue.md`](opening-an-issue.md)) and wait for a go-ahead from the maintainer.
- Large change (new feature, behavior change, several areas): agree on the approach in the issue before coding. Plan
  however you like; what matters is that the maintainer agrees with the direction before the heavy lifting.

## 2. Prepare the branch

Without write access, **fork** the repository on GitHub and clone your fork. With access, clone the repository directly.

```powershell
git clone https://github.com/<you>/piloto.git
cd piloto
git remote add upstream https://github.com/Lordymine/piloto.git   # fork only
git fetch upstream
git switch -c fix/voice-groq-429 upstream/master                     # or origin/master, without a fork
```

Branch name: `<type>/<short-subject-with-hyphens>`, using the Conventional Commits type:
`feat/…`, `fix/…`, `docs/…`, `refactor/…`, `chore/…`, `test/…` (also `ci/…` and `perf/…`).

## 3. Make the change and the commits

- One subject per PR. If something else comes up along the way, note it in an issue and open another PR.
- Commits in Conventional Commits (`fix(voice): …`). Since the merge is a squash, the **PR title** matters most, but
  well-written commits help the review.
- Update the documentation alongside: the `README.md` of the `src/Piloto/…` folder you changed (a new file goes into
  the table), `docs/` when the workflow changes, and `CHANGELOG.md` under **[Unreleased]** if app users will notice the
  change.
- Changed a behavior? Update or add the tests in `tests/Piloto.Tests` in the same PR.

## 4. Run everything on your machine

```powershell
$env:TEMP = "$PWD\obj\tmp"; $env:TMP = $env:TEMP
dotnet build Piloto.sln                 # 0 warnings
dotnet test                             # 0 failures
```

Then run the desktop modes for the area you changed (table in `CONTRIBUTING.md`, "Before the PR"); each one ends with a
line like `[--bar-test] OK · exit 0 · 12.3 s`. The rules (never Notepad, Paint closes without saving, keep the mouse
still, the real volume is never touched) are in [`testing.md`](testing.md).

## 5. Open the PR

```powershell
git push -u origin fix/voice-groq-429
```

On GitHub, click **Compare & pull request**, with base **`Lordymine/piloto` › `master`**. The PR form already contains the
template (`.github/PULL_REQUEST_TEMPLATE.md`). Fill in:

- **Title** in Conventional Commits, in English, starting with a lowercase letter, short (up to ~72 characters). It
  becomes the commit message on `master` and is checked by the `pr-title` check.

  | Right | Wrong | Why |
  |---|---|---|
  | `fix(voice): resume Groq transcription after a 429` | `Fix Groq` | No type |
  | `feat(agent): zoom action in agent mode` | `feat: Add zoom` | Description starts in uppercase |
  | `docs: how to test the installer` | `docs(): installer` | Empty scope |
  | `feat(connection)!: remove MiniCPM` | `feat: remove MiniCPM (breaking)` | Breaking change without `!` / `BREAKING CHANGE` |

- **What changes and why:** the problem, the solution and what was left out.
- **Related issue:** `Closes #123` closes the issue on merge (use `Refs #123` if it does not).
- **Type of change** and **how it was tested:** tick what you actually ran and list the desktop modes. Describe the
  manual tests (steps and result).
- **Screenshots** if you changed the interface: before and after, in the light and dark themes when it makes a
  difference. Crop to the Piloto window only and make sure nothing private shows (e-mails, names, tabs, keys,
  conversations).
- **Logs:** if you need to show them, paste only the relevant lines of the diagnostic log
  (`%LOCALAPPDATA%\SkydiveWindows\logs\piloto-YYYYMMDD.log`) after reviewing them: it records the requests typed into
  the bar.

Open it as a **Draft** if you are still working on it; mark it **Ready for review** when the checklist is complete.

## 6. The checks

Three checks run on the PR and must be green: `build-test` (build and tests), `pr-title` (title) and `codeql` (security
analysis). If one fails, open **Details**, fix it on the same branch and push: the checks run again (the previous run is
cancelled).

## 7. The review

- The maintainer reviews (they are the code owner). Reply to every comment: fix it and say what you did ("done in
  abc123"), or explain why not. Do not resolve a conversation someone else opened without agreeing on it.
- Make the fixes with **new commits** on the same branch, without rewriting history that has already been reviewed; the
  squash combines everything at the end. Each new push dismisses the previous approval.
- Technical disagreement is normal: bring data (a test, a measurement, a screenshot).

## 8. Update the branch

If `master` has moved on and GitHub asks you to update:

```powershell
git fetch upstream            # or origin, without a fork
git merge upstream/master       # resolve conflicts, run the tests again
git push
```

(`git rebase upstream/master` + `git push --force-with-lease` also works, but only on **your** branch and preferably
before the review starts.) GitHub's **Update branch** button does the merge for you when there are no conflicts.

## 9. The merge

With the approval and green checks, the maintainer does the **squash merge**. The branch is deleted on GitHub; delete
your local one with `git switch master && git pull && git branch -d fix/voice-groq-429`.
