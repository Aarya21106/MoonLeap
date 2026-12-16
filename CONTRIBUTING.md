# Contributing to MoonLeap

Thanks for helping. Bug reports, ideas, documentation fixes and pull requests are all welcome.

By taking part you agree to follow the [Code of Conduct](CODE_OF_CONDUCT.md). To report a security problem, follow [SECURITY.md](SECURITY.md) instead of opening a public issue.

## Ways to help

- **Report a bug.** [Open a bug report](https://github.com/Cosmos-0118/MoonLeap/issues/new/choose) with your version, Windows build, speech model, what you said and what the notch showed. A misheard or misunderstood phrase is a useful report: the exact words are the test case.
- **Suggest a command or feature.** Explain the problem first, and give the phrases you would say.
- **Improve the docs.** [`docs/FINDINGS.md`](docs/FINDINGS.md) records what was tried and why; corrections and better measurements are as useful as code.
- **Send a pull request.** For anything larger than a small fix, open an issue first so we can agree on the approach before you spend time on it.

## Set up a development environment

You need:

- **Windows 10 version 2004 or later, x64.** The hotkey, microphone, notch and settings app use Win32 and WPF, so MoonLeap only builds fully and runs on Windows.
- **The [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).** The exact version and roll-forward policy are in [`global.json`](global.json).
- **A speech model** to run the app (not to build it or run the tests). Run the app, hold Ctrl+Win, and Settings → Speech opens so you can press **Install**; see [`docs/models.md`](docs/models.md). A `models` folder at the repository root also works and is git-ignored.
- **Visual Studio Build Tools with the "Desktop development with C++" workload**, only if you want to publish with Native AOT.

```powershell
git clone https://github.com/Cosmos-0118/MoonLeap.git
cd MoonLeap

dotnet build MoonLeap.slnx
dotnet run --project src/MoonLeap.TrayHost        # hold Ctrl+Win and speak
```

Run builds and tests from Windows (PowerShell or `dotnet.exe`), not from a Linux `dotnet`: the platform projects target `net10.0-windows`. If you work in WSL, keep the repository on the Linux or the Windows side consistently and call `dotnet.exe`.

A running `MoonLeap.TrayHost.exe` locks its own executable. Build to another folder while it runs: `dotnet build -p:OutDir=artifacts/check/`.

### Project layout

| Folder | What is in it |
| --- | --- |
| `src/MoonLeap.Core` | Pure logic with no Windows APIs: hotkey chord machine, language understanding, matching, safety rules. Fully unit-tested. |
| `src/MoonLeap.Platform.Windows` | Win32 through CsWin32: keyboard hook, microphone, app discovery and launching, window closing, Chrome, WhatsApp, the notch, stores for learned data. |
| `src/MoonLeap.Speech` | The sherpa-onnx Parakeet recognizer and the hotword builder. |
| `src/MoonLeap.TrayHost` | The always-on executable (Native AOT). |
| `src/MoonLeap.Settings` | The separate WPF settings app. |
| `tools/MoonLeap.Eval` | Compares speech models on recordings. |
| `tools/MoonLeap.UiPreview` | Renders every notch state to PNG without running the app. |
| `tests/MoonLeap.Core.Tests` | The xUnit test suite. |
| `docs/` | [Architecture](docs/architecture.md), [findings and decisions](docs/FINDINGS.md), [speech models](docs/models.md). |

## Run the tests

```powershell
dotnet build MoonLeap.slnx -c Release
dotnet test tests/MoonLeap.Core.Tests/MoonLeap.Core.Tests.csproj -c Release --no-build
```

The tests need no microphone and no speech model. `UtteranceAccuracyTests` checks the command pipeline against [`tests/MoonLeap.Core.Tests/Data/utterances.tsv`](tests/MoonLeap.Core.Tests/Data/utterances.tsv); when you fix a misunderstood phrase, add it there as a line and the test keeps it fixed.

Typed mode tests a phrase without speaking. Add `--dry` to see what would happen without doing it:

```powershell
dotnet run --project src/MoonLeap.TrayHost -- --say "close notepad" --dry
```

Without `--dry`, typed commands act on your real windows.

## Native AOT publish

```powershell
dotnet publish src/MoonLeap.TrayHost -c Release -r win-x64 -o artifacts/trayhost
```

If the linker is not found (Visual Studio 2026 is not recognised yet by the AOT tooling), publish from a Developer Command Prompt and add `-p:IlcUseEnvironmentalTools=true`. See the [README](README.md#native-aot-publish).

## Code style

- Formatting follows [`.editorconfig`](.editorconfig): UTF-8, LF line endings, four spaces.
- Warnings are errors (`Directory.Build.props`). Fix them rather than suppressing them; explain any suppression with a comment.
- `MoonLeap.Core` stays free of Windows APIs so it can be tested anywhere. Anything that touches Win32 belongs in `MoonLeap.Platform.Windows`.
- MoonLeap must stay tiny: no model or heavy work before the first key press, about 0% idle CPU, and nothing that runs on a timer without a reason.
- Anything that acts on the PC and cannot be undone asks first.

## Pull requests

1. Fork the repository and create a branch from `main`.
2. Make one focused change, with tests.
3. Make sure `dotnet build MoonLeap.slnx -c Release` and the tests above pass.
4. Open the pull request and fill in the template.

CI builds the solution, runs the tests and does a Native AOT publish. The **CI result** check must pass before a pull request can be merged. CodeQL also scans every pull request.

## Releases

Releases are cut by the maintainer: update `CHANGELOG.md`, then push a tag such as `v0.1.0`. The [release workflow](.github/workflows/release.yml) tests, publishes, builds the installer, zips, checksums and attests the build, and attaches it to the GitHub release.
