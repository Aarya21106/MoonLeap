<div align="center">

# MoonLeap

### Hold a key. Say it. Done.

A tiny, always-ready voice assistant for Windows.<br />
Speech is understood on your PC, so nothing you say leaves it.

[![Build](https://img.shields.io/github/actions/workflow/status/Cosmos-0118/MoonLeap/ci.yml?branch=main&style=for-the-badge&label=build)](https://github.com/Cosmos-0118/MoonLeap/actions/workflows/ci.yml)
[![CodeQL](https://img.shields.io/github/actions/workflow/status/Cosmos-0118/MoonLeap/codeql.yml?branch=main&style=for-the-badge&label=codeql)](https://github.com/Cosmos-0118/MoonLeap/actions/workflows/codeql.yml)
[![Release](https://img.shields.io/github/v/release/Cosmos-0118/MoonLeap?style=for-the-badge&color=7C3AED)](https://github.com/Cosmos-0118/MoonLeap/releases/latest)

![Windows 10 | 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square&logo=windows11&logoColor=white)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![Native AOT](https://img.shields.io/badge/Native-AOT-2563EB?style=flat-square)

**[⬇️ Download](https://github.com/Cosmos-0118/MoonLeap/releases/latest)** &nbsp;·&nbsp;
**[✨ What it can do](#what-it-can-do)** &nbsp;·&nbsp;
**[🔒 Privacy](#privacy)** &nbsp;·&nbsp;
**[🛠️ Build](#build-from-source)** &nbsp;·&nbsp;
**[🐞 Report a bug](https://github.com/Cosmos-0118/MoonLeap/issues/new/choose)**

</div>

## Why MoonLeap?

Opening an app, closing a pile of browser windows or starting a WhatsApp message should not take a mouse. MoonLeap sits in the tray using almost nothing, and when you hold **Ctrl+Win** and speak, the right thing happens.

|  |  |
| :-- | :-- |
| ⚡ **Fast** | Parakeet transcribes a command in about 100 to 300 ms after you let go. The speech model loads on your first press and takes no memory before that. |
| 🔒 **Private** | Recognition runs on your PC. No audio, text, contacts or app lists are uploaded. |
| 🎯 **Forgiving** | Misheard app names are matched by sound and by how often and how recently you use each app, so "spot a fly" still opens Spotify. |
| 🛡️ **Careful** | Force-closing an app and sending a message both ask first. MoonLeap never guesses on something it cannot undo. |
| 🪶 **Tiny** | A Native AOT host of a few MB, about 0% idle CPU, and a notch drawn with a native window instead of a UI framework. |

## Get started

**Windows 10 (version 2004) or later · x64.** The speech model is not bundled because it is large; you install the one you want from Settings.

1. Download `MoonLeap-<version>-setup.exe` from [the latest release](https://github.com/Cosmos-0118/MoonLeap/releases/latest) and run it. It installs for your account only (no administrator rights), adds MoonLeap to the Start menu, and can start MoonLeap when you sign in. Nothing else is needed: the settings app carries its own .NET runtime.
2. At the end of setup, MoonLeap Settings opens on a first install. In **Settings → Speech**, press **Install** next to a model (about 100 to 480 MB) and wait for the download.
3. Hold **Ctrl+Win**, speak and release.

Prefer not to install? `MoonLeap-<version>-win-x64.zip` holds the same files: extract the whole archive into a folder and run `MoonLeap.TrayHost.exe`. Uninstall MoonLeap from **Settings → Apps**; it asks whether to keep your settings and speech models.

You can uninstall a model from the same page at any time. [`docs/models.md`](docs/models.md) lists the models and how they compare.

Each release also carries `SHA256SUMS.txt`. Once the repository is public, it also carries a build attestation that records which workflow run produced the files; GitHub does not store attestations for private personal repositories. [Security → Verifying a download](SECURITY.md#verifying-a-download) shows how to check it.

> [!NOTE]
> The installer and the app are unsigned, so Windows SmartScreen may warn when you run them (**More info → Run anyway**).

## What it can do

Hold **Ctrl+Win** and speak. MoonLeap transcribes when you release.

| Say | What happens |
| :-- | :-- |
| "open V S Code", "launch Spotify" | Opens the app, even if its name was misheard |
| "close Chrome", "close all browsers", "quit Notepad" | Closes apps; "force close X" asks first |
| "maximize Chrome", "make Spotify full screen", "hide Spotify", "restore Chrome", "open Chrome full screen" | Changes a window. Hide is minimize, so the taskbar button always brings it back. "This window" means the one in front |
| "new desktop", "go to desktop 2", "next desktop" | Virtual desktops (Windows 11 22H2 or later) |
| "move Chrome to desktop 2", "open Notepad on a new desktop" | Moves an app's windows to a desktop and switches there; an app that is already open is moved, not started twice |
| "open power plan", "open device manager", "open Wi-Fi settings" | Opens Windows settings and tools from a fixed allowlist ([`SystemSettings.cs`](src/MoonLeap.Platform.Windows)) |
| "open downloads", "open the pictures folder", "open recycle bin", "open this folder" | Opens that place in File Explorer, or brings the window that already shows it forward. "Open desktop", "open pictures" and "open file explorer" keep their usual meaning |
| "open in terminal", "powershell here", "open this folder in command prompt", "open downloads in VS Code" | Starts Windows Terminal, PowerShell, Command Prompt or an app in the folder Explorer is showing (or the place you name) |
| "create a folder called invoices", "new folder photos in downloads", "create a file called notes dot txt" | Creates it, then selects it in Explorer. Nothing is replaced, deleted, renamed or moved |
| "copy this path", "copy the downloads path" | Puts the full path on the clipboard |
| "search Chrome for best mechanical keyboard" | Searches in Chrome ("open Chrome and search for ..." works too) |
| "open WhatsApp chat with Mom" | Opens the chat |
| "message Rahul on WhatsApp I'll be late" | Types the message, then sends only after you say **yes** or press **Y** |
| "search WhatsApp for invoice" | Searches WhatsApp |

Yes/no questions ("Did you mean ...?") are answered by voice: hold Ctrl+Win and say "yes" or "no", or press **Y** / **N**.

WhatsApp contacts come from `%APPDATA%\MoonLeap\contacts.json`, for example `{ "Mom": "+919812345678" }`.

### The notch and settings

- The **notch** is a small pill at the top centre of the screen. It grows to show *Listening* with live text, then the action ("Opening Google Chrome") and the result.
- **Settings** is a separate WPF app in light and dark themes. Open it from the tray icon (left-click, or right-click → Settings). It writes `%APPDATA%\MoonLeap\settings.json` and the running host reloads it live. Options marked "Restart" (speech model, hotwords, unload time) apply on the next start.

### Try a phrase without speaking

```powershell
MoonLeap.TrayHost.exe --say "open notepad" --dry   # shows what would happen
MoonLeap.TrayHost.exe --say "open notepad"         # does it, on your real windows
MoonLeap.TrayHost.exe --list-running
```

## Privacy

Everything stays on your PC. The only network use is the model download you start with **Install** in Settings; nothing you say is uploaded.

| File | Content |
| :-- | :-- |
| `%LOCALAPPDATA%\MoonLeap\apps-cache.json` | Installed apps |
| `%LOCALAPPDATA%\MoonLeap\process-map.json` | Processes learned per app |
| `%LOCALAPPDATA%\MoonLeap\usage.json` | How often and how recently you open each app |
| `%APPDATA%\MoonLeap\learned-aliases.json` | Names you confirmed |
| `%APPDATA%\MoonLeap\contacts.json` | Your WhatsApp contacts |
| `%APPDATA%\MoonLeap\settings.json` | Settings |
| `%LOCALAPPDATA%\MoonLeap\models\` | Speech models you installed |

Delete the folders to forget everything. Audio is not saved unless you set `MOONLEAP_DEBUG_WAV=1`, which keeps the last utterance in `%TEMP%\moonleap-last.wav` for debugging.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (pinned in [`global.json`](global.json)) on Windows. Run these from Windows, not from a Linux `dotnet`.

```powershell
git clone https://github.com/Cosmos-0118/MoonLeap.git
cd MoonLeap

dotnet build MoonLeap.slnx                         # builds everything, so MoonLeap.Settings.exe exists
dotnet test tests/MoonLeap.Core.Tests              # no microphone or model needed
dotnet run --project src/MoonLeap.TrayHost         # hold Ctrl+Win and speak
```

The host finds `MoonLeap.Settings.exe` next to itself, or under `src/MoonLeap.Settings/bin` when running from source.

### Native AOT publish

The AOT tooling does not recognise Visual Studio 2026 (v18) yet, so publish from a Visual Studio developer environment and tell ILCompiler to use its tools:

```bat
"C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat"
dotnet publish src/MoonLeap.TrayHost -c Release -r win-x64 -o artifacts/trayhost -p:IlcUseEnvironmentalTools=true
```

On a machine with Visual Studio 2022, plain `dotnet publish src/MoonLeap.TrayHost -c Release -r win-x64 -o artifacts/trayhost` is enough.

### Preview without running the app

- `tools/MoonLeap.UiPreview <outDir> [scale]` renders every notch state to PNG.
- `MoonLeap.Settings.exe --screenshots <dir> [--size 600x640] [--query "task manager"]` saves every settings page; pass a small or large size to check the responsive layout, and a query to capture the command guide with a search typed in.
- `tools/MoonLeap.Eval` compares speech models on recordings.

## Project layout

| Folder | What is in it |
| :-- | :-- |
| `src/MoonLeap.Core` | Pure logic: hotkey chord machine, language understanding, matching, safety rules |
| `src/MoonLeap.Platform.Windows` | Win32: keyboard hook, microphone, apps, windows, Chrome, WhatsApp, the notch |
| `src/MoonLeap.Speech` | sherpa-onnx Parakeet recognizer and hotword builder |
| `src/MoonLeap.TrayHost` | The always-on Native AOT executable |
| `src/MoonLeap.Settings` | The WPF settings app |
| `tools/` | Model evaluation and UI preview |
| `tests/` | xUnit tests |
| `docs/` | [Architecture](docs/architecture.md), [findings and decisions](docs/FINDINGS.md), [speech models](docs/models.md) |

[`REQUIREMENTS.md`](REQUIREMENTS.md) is the original brief with the performance targets: hotkey to indicator under 100 ms, end of speech to action under 500 ms, about 0% idle CPU, cold start under 1 s.

## Contributing

Bug reports, ideas and pull requests are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) first, and the [Code of Conduct](CODE_OF_CONDUCT.md). Report security problems privately as described in [SECURITY.md](SECURITY.md). Changes are listed in [CHANGELOG.md](CHANGELOG.md).

## Acknowledgements

- [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) runs the speech models.
- [Silero VAD](https://github.com/snakers4/silero-vad) (MIT) finds where speech is in a recording before it is sent to the optional cloud engine.
- [NVIDIA Parakeet](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v2) provides the speech weights (CC BY 4.0). NVIDIA does not endorse MoonLeap.
- [CsWin32](https://github.com/microsoft/CsWin32) generates the Win32 bindings, and [NAudio](https://github.com/naudio/NAudio) handles audio capture.
- [CMU Pronouncing Dictionary](http://www.speech.cs.cmu.edu/cgi-bin/cmudict) powers sound-based name matching.

## License

Not decided yet. Until it is, testing builds are covered only by the interim pre-release terms in [`installer/EULA.txt`](installer/EULA.txt), which the installer asks you to accept, and which are for invited developers and testers. Third-party speech models keep their own licenses; see [`docs/models.md`](docs/models.md).
