<div align="center">

<img src="src/Ordexa.App/Assets/Brand/ordexa-symbol-256.svg" alt="Ordexa logo" width="96" height="96">

# Ordexa

**Find, preview and organize the files scattered around your Windows PC, in a few clicks, with undo.**

[![CI](https://github.com/dcCarreto/Ordexa/actions/workflows/ci.yml/badge.svg)](https://github.com/dcCarreto/Ordexa/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/dcCarreto/Ordexa?sort=semver)](https://github.com/dcCarreto/Ordexa/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)

[Download](https://github.com/dcCarreto/Ordexa/releases/latest) ·
[Privacy](PRIVACY.md) ·
[Contributing](CONTRIBUTING.md)

</div>

---

Downloads, Desktop, Documents… files pile up everywhere. Ordexa gathers them in one list, shows each one with a
native preview and lets you move, copy, rename and delete them in a few clicks. Every operation can be undone, and
Ordexa **never lists or touches Windows or program files**.

## Features

- **One list for all your folders**: pick the folders to watch; Ordexa lists their files with name, size, date and type.
- **Native previews**: Office, OpenDocument, PDF, SVG, images, audio and video, right inside the app.
- **Fast file operations**: move, copy, rename and delete (to the Recycle Bin), one by one or in batch, with undo.
- **Batch rename**: rename many files at once with a live preview of the new names.
- **Cleanup**: find duplicates, large files and old files.
- **Sorting rules**: your own rules, applied when you ask ("PDFs from Downloads go to Invoices").
- **Photos by date**: sort photos into year/month folders by the date they were taken.
- **Notification area**: optionally stay in the tray and tell you when new files arrive.
- **Safe by design**: a safety filter and a critical-file blacklist keep system and program files out of reach.
- **Automatic updates**: checks for a new version once a day, verifies its SHA-256 and asks before installing.
- **Two languages**: English and Portuguese (Brazil). Dark theme, with Windows high contrast respected.

## Install

1. Download `Ordexa-Setup-<version>.exe` from the [latest release](https://github.com/dcCarreto/Ordexa/releases/latest).
2. Run it and pick your language.

Requires Windows 10 (version 2004, build 19041) or later, x64. The installer is self-contained: no .NET install needed.

## Privacy

Ordexa works on your PC and sends nothing about you or your files. Its only internet access is the daily update
check against this repository's releases, which you can turn off in Settings. Details in [PRIVACY.md](PRIVACY.md).

Settings, history and the error log live in `%LocalAppData%\Ordexa`.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows 10 (19041) or later.

```powershell
git clone https://github.com/dcCarreto/Ordexa.git
cd Ordexa
dotnet build Ordexa.slnx
dotnet run --project src/Ordexa.App
```

Local builds never check for updates.

## Tests

The tests move files to the Recycle Bin and drive the real app, so they run inside **Windows Sandbox**, never on your
own system:

```powershell
# once, as administrator (then restart):
Enable-WindowsOptionalFeature -Online -FeatureName Containers-DisposableClientVM -All

.\tests\sandbox\start-sandbox.ps1   # builds, generates test files, opens the sandbox
.\tests\sandbox\run-all.ps1         # every step, with a PASS/FAIL summary
```

- `tests/Ordexa.Core.Tests`: unit tests of the core rules (safety filter, operations, batch rename, updates). The
  sandbox runs them in its `unit-tests` step, and CI runs them on every pull request.
- `tests/sandbox/steps`: end-to-end steps, one file per area.

## Installer

```powershell
winget install JRSoftware.InnoSetup   # once
.\installer\build-installer.ps1       # publishes the app and writes dist\Ordexa-Setup-<version>.exe
```

Brand images (app icon, installer pictures) are generated from the SVGs with `dotnet run --file installer/make-brand.cs`.

## Releases

Every pull request merged into `main` publishes a new release automatically: GitHub Actions runs the tests, builds the
installer and attaches it to a GitHub release. The pull request's label picks the version (`X.Y.Z`, starting at
`0.0.1`):

| Label | Bump | Example |
|---|---|---|
| `hotfix` | third number | `1.4.2` → `1.4.3` |
| `update` | second number | `1.4.2` → `1.5.0` |
| `major update` | first number | `1.4.2` → `2.0.0` |

See [CONTRIBUTING.md](CONTRIBUTING.md) for the branch and pull request workflow.

## Project layout

| Folder | What |
|---|---|
| `src/Ordexa.Core` | Rules without UI: scanning, safety filter and critical-file blacklist, file operations, undo, batch rename, sorting rules, duplicates, updates |
| `src/Ordexa.App` | WPF app: main window, dialogs, previews, notification-area icon, automatic updates; texts in `Resources/Strings.*.xaml` |
| `tests/` | Unit tests and the Windows Sandbox harness |
| `installer/` | Inno Setup script, brand assets, third-party notices |
| `.github/` | CI, pull request rules and the release workflow |

## Contributing

Contributions are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request.

## License

[MIT](LICENSE) © Denis. Third-party notices are in [`installer/notices`](installer/notices).
