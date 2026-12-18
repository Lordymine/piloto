<!--
PR title in Conventional Commits format (it becomes the commit on squash merge), for example:
  feat(voice): configurable wake word
  fix(agent): approved click is not repeated after a hover
Guide: docs/opening-a-pull-request.md. Never paste API keys, tokens or personal data here.
-->

## What changes and why

<!-- The problem, the solution and what is left out. Large change: agree on the approach in the issue before opening the PR. -->

## Related issue

Closes #

## Type of change

- [ ] `feat` — new feature
- [ ] `fix` — bug fix
- [ ] `docs` — documentation only
- [ ] `refactor` — reorganization without changing behavior
- [ ] `test` — tests only
- [ ] `perf` — performance
- [ ] `ci` / `chore` — CI, build, dependencies, maintenance
- [ ] Breaking change (`!` in the title or `BREAKING CHANGE` in the body)

## How it was tested

- [ ] `dotnet build Piloto.sln` with no warnings
- [ ] `dotnet test` with no failures
- [ ] Desktop modes for the changed area (`bin/DesktopTests/net10.0-windows/Piloto.DesktopTests.exe …`), which ones:
      <!-- e.g. --settings-test --bar-test --ui-audit -->
- [ ] Manual tests in the app (describe below)

<!-- Manual steps and result. -->

## Checklist

- [ ] `CHANGELOG.md` updated under `[Unreleased]` (if it changes something users notice)
- [ ] Documentation updated (`docs/`, the `README.md` of the changed folder in `src/Piloto/…`, file table)
- [ ] New or updated tests for the changed behavior (`tests/Piloto.Tests`)
- [ ] No API keys, tokens, `preferences.json`, personal logs or files from `models/` in the diff
- [ ] PR title in Conventional Commits

## Screenshots

<!-- Required if you changed the interface: before and after, light and dark themes when it makes a difference. Make
sure nothing private shows. -->
