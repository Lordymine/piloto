# Piloto governance

How decisions and changes make it into the repository <https://github.com/Lordymine/piloto>. The day-to-day workflow
for contributors is in [`CONTRIBUTING.md`](../CONTRIBUTING.md).

## Roles

| Role | Who | What they do |
|---|---|---|
| Maintainer | [@Lordymine](https://github.com/Lordymine) | Agrees on the approach for large changes in issues, reviews and merges PRs, publishes releases, handles security and the Code of Conduct. Code owner of the whole repository (`.github/CODEOWNERS`). |
| Contributor | Anyone | Opens issues and PRs (from a fork or a branch), responds to review. |

Only the maintainer merges. There are no other roles for now.

## The `master` branch

`master` is the main branch and the only long-lived one. It is protected by a ruleset:

- **Every change goes through a pull request.** Nobody pushes directly to `master`, not even the maintainer.
- **1 approval**, which must come from a code owner (`@Lordymine`). A new push to the PR dismisses the previous
  approval.
- **Required checks** green, with the branch up to date with `master`.
- **Linear history:** merges are always **squash** merges (one commit per PR, with the PR title as the message).
- **No force push and no deletion** of `master`.
- The administrator can only bypass the ruleset **through a pull request** (for example, to merge an urgent fix without
  waiting for a second person); never with a direct push.

### Required checks

The names below are the ones shown on the PR and the ones that go into the ruleset:

| Check | Workflow (`.github/workflows/`) | What it requires |
|---|---|---|
| `build-test` | `quality.yml` ("Quality") | Build with no warnings and `dotnet test` with no failures |
| `pr-title` | `commitlint.yml` ("PR title") | PR title in Conventional Commits |
| `codeql` | `codeql.yml` ("CodeQL") | The CodeQL analysis for C# completes |

All three run on every pull request to `master`, with no path filter, so they always report. CodeQL alerts are under
*Security › Code scanning*; the maintainer decides which ones block the merge.

Outside the required checks: `release` (`release.yml`, runs only on a `v*` tag) and Dependabot PRs (`dependabot.yml`,
NuGet and GitHub Actions, every Monday, with `chore(deps): …` messages), which go through the same checks and the same
review.

## Releases

1. The version and `CHANGELOG.md` are updated in a PR (`chore: release X.Y.Z`), reviewed and merged like any other.
2. The maintainer creates the `vX.Y.Z` tag on the `master` commit and pushes it.
3. The `release.yml` workflow checks the version, runs the build and tests, builds the Velopack installer and publishes
   the release as a pre-release, with the notes from the CHANGELOG section. The installed app finds it through "Check
   for Updates".

Details in "Publishing a version" in [`CONTRIBUTING.md`](../CONTRIBUTING.md#publishing-a-version).

## Security and conduct

- Vulnerabilities: only through the private channel ([`SECURITY.md`](../SECURITY.md)).
- Conduct: [`CODE_OF_CONDUCT.md`](../CODE_OF_CONDUCT.md) (Contributor Covenant 2.1), reports through the same private
  channel.

## What the maintainer configures on GitHub

None of this lives in a file; it is done in the repository settings:

1. **Settings › General:** default branch `master`; under *Pull Requests*, leave only **Allow squash merging** enabled
   (with the PR title as the default message) and turn on **Automatically delete head branches**.
2. **Settings › Rules › Rulesets › New branch ruleset** (target: the default branch, `master`), with *Enforcement: Active*:
   - *Restrict deletions* and *Block force pushes*;
   - *Require linear history*;
   - *Require a pull request before merging*: 1 approval, *Require review from Code Owners*, *Dismiss stale pull
     request approvals when new commits are pushed*, *Require conversation resolution before merging*;
   - *Require status checks to pass*: `build-test`, `pr-title` and `codeql`, with *Require branches to be up to date
     before merging*;
   - *Bypass list*: the **Repository admin** role with the **For pull requests only** option.
3. **Settings › Code security:**
   - *Secret scanning* and *Push protection* on;
   - *Dependabot alerts* (and *Dependabot security updates*) on;
   - *Private vulnerability reporting* on (it is the `SECURITY.md` channel);
   - *Code scanning*: the `codeql.yml` workflow already runs the analysis (do not enable the *default setup*, which
     would duplicate it).
4. **Labels:** `bug`, `enhancement`, `question`, `triage` (used by the issue forms) and `dependencies` (used by
   Dependabot).
5. **Actions › General:** *Workflow permissions* set to **Read repository contents** (each workflow declares what it
   needs; `release.yml` asks for `contents: write`).
