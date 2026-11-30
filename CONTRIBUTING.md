# Contributing to Ordexa

Thanks for helping. This page explains how changes get from your machine into a release.

## Branches

| Branch | Purpose |
|---|---|
| `main` | Released code. **Every merge into `main` publishes a new release.** |
| `dev` | Integration branch. All changes land here first and are tested together before going to `main`. |

Nobody pushes to `main` or `dev` directly. **Every change goes through a pull request.**

## Workflow

1. Branch off `dev`:
   ```powershell
   git switch dev
   git pull
   git switch -c feature/short-description   # or fix/..., docs/..., chore/...
   ```
2. Commit your work and push the branch.
3. Open a pull request **into `dev`**. CI must pass. Use **Squash and merge**.
4. When `dev` is ready to ship, open a pull request **from `dev` into `main`**, add **one release label** (below)
   and merge it with **Create a merge commit** (keeps `dev` and `main` in step).
5. The merge into `main` builds and publishes the release on its own. Nothing else to do.

Pull requests into `main` that do not come from `dev`, or that have no release label or more than one, fail the
`release-label` check and cannot be merged.

## Versioning

Releases are numbered `X.Y.Z` and start at `0.0.1`. The label on the pull request into `main` decides the next number:

| Label | When | Bump | Example |
|---|---|---|---|
| `hotfix` | Bug fixes only | `X.Y.Z+1` | `1.4.2` → `1.4.3` |
| `update` | New features or improvements | `X.Y+1.0` | `1.4.2` → `1.5.0` |
| `major update` | Big changes, redesigns, breaking changes | `X+1.0.0` | `1.4.2` → `2.0.0` |

The release is tagged `vX.Y.Z`, gets generated release notes and the installer `Ordexa-Setup-X.Y.Z.exe`. Installed
copies of Ordexa find it and offer the update. Do not edit version numbers by hand: the release workflow sets them.

## Before you open a pull request

- `dotnet build Ordexa.slnx` builds with no new warnings.
- Run the tests in Windows Sandbox (see [README](README.md#tests)). Never run them on your own system: they use the
  real Recycle Bin.
- New behavior gets a test: a unit test in `tests/Ordexa.Core.Tests` for core rules, or a step in
  `tests/sandbox/steps` for the UI.
- Any text shown to users goes in **both** `src/Ordexa.App/Resources/Strings.en.xaml` and `Strings.pt-BR.xaml`.
- If a change affects what Ordexa stores or sends, update [PRIVACY.md](PRIVACY.md).

## Conventions

- Code, comments and commit messages are in English. The UI ships in English and Portuguese (Brazil).
- Commit messages: short imperative summary (`Fix preview of empty PDFs`), details in the body when needed.
- Keep `Ordexa.Core` free of UI code.
- Safety first: Ordexa must never list or touch Windows or program files. Changes to `SafetyFilter` or
  `CriticalPaths` need tests.

## Reporting bugs

Open an issue with the Ordexa version (the **About** button), your Windows version, the steps to reproduce and, if there
is one, the relevant part of `%LocalAppData%\Ordexa\log.txt` (check it for file paths you do not want to share).

## License

By contributing, you agree that your contributions are licensed under the [MIT License](LICENSE).
