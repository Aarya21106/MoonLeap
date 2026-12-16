# Architecture

How MoonLeap fits together. [`FINDINGS.md`](FINDINGS.md) has the history, measurements and rejected alternatives; this page is the map.

## Shape

```
 Ctrl+Win held ──► keyboard hook ──► HotkeyChordMachine ──► microphone capture
                   (Platform.Windows)     (Core)               (Platform.Windows)
                                                                     │ audio (16 kHz mono)
                                                                     ▼
                                          Parakeet via sherpa-onnx (Speech)  ◄── model loads on first press
                                                                     │ text
                                                                     ▼
              TextNormalizer ► IntentParser ► CommandParser ► matcher / interpreter (Core)
                                                                     │ structured command
                                                                     ▼
                         safety rules + confirmation ──► launch / close / Chrome / WhatsApp (Platform.Windows)
                                                                     │
                                                                     ▼
                                                        the notch shows listening ► action ► result
```

## Projects

| Project | Target | Responsibility |
| --- | --- | --- |
| `MoonLeap.Core` | `net10.0` | Everything that can be decided without Windows: the hotkey state machine, text normalization, intent and command parsing, app matching, usage prior, alias policy, safety rules, and the speech model catalog and locations (`Models/`). Unit-tested anywhere. |
| `MoonLeap.Platform.Windows` | `net10.0-windows` | Win32 through CsWin32: the low-level keyboard hook, microphone, app catalog and launching, running-app discovery, closing and focusing windows, Chrome and WhatsApp integration, the notch, and the stores for learned data. |
| `MoonLeap.Speech` | `net10.0` | The sherpa-onnx Parakeet recognizer, audio framing, and the hotword builder. |
| `MoonLeap.TrayHost` | `net10.0-windows`, Native AOT | The always-on executable: tray icon, hotkey loop, command handling, confirmation flow, live preview. |
| `MoonLeap.Settings` | `net10.0-windows`, WPF | A separate process for settings, so the always-on host stays tiny. Writes `%APPDATA%\MoonLeap\settings.json`; the host reloads it live. Also downloads, verifies and installs speech models (`Models/ModelInstaller.cs`), so the host never touches the network. |
| `MoonLeap.Eval`, `MoonLeap.UiPreview` | tools | Model comparison on recordings; rendering notch states and settings pages to PNG. |

Dependencies point one way: `TrayHost` → `Speech` / `Platform.Windows` → `Core`. `Core` references nothing.

## Key decisions

- **Hotkey.** `RegisterHotKey` cannot bind a modifier-only chord, so a `WH_KEYBOARD_LL` hook on a dedicated thread feeds a channel, and the pure `HotkeyChordMachine` decides what the keys mean. A synthetic key tap at chord start stops the Start menu opening on release. Keys are never swallowed.
- **Capture.** Three stages that never wait on each other: the hotkey loop only starts and stops recordings, a second stage turns each recording into text in order and routes it (message text, an answer to an open question, or a command), and a third runs commands one at a time. A slow command or a waiting question therefore cannot make MoonLeap miss the next press. `PushToTalkRecorder` keeps recording after the release until the word being said has ended (the release-tail setting is the minimum, 450 ms more is the limit), and keeps the microphone open for 3 s after a recording and while a question waits, so a quick follow-up or a quick "yes" starts instantly and includes the 300 ms before the press. `NotchDirector` decides what the notch shows when a held key, a running command and an open question all want it.
- **Speech.** Fully local. The model loads on the first press (overlapping with speech) and unloads after an idle time, so the idle process is small. The host picks the model folder each time it loads, so a model installed or chosen in Settings needs no restart, and the host starts fine with no model. Audio over 10 s is decoded in pieces cut at pauses to bound memory.
- **Understanding.** Rules, not an LLM: a normalizer, an intent parser for search and WhatsApp, a command parser for app verbs, and a phonetic and usage-aware matcher that copes with misheard app names. Brand words are handled in the matcher, not the recognizer.
- **Safety.** Destructive actions (force close, sending a message) ask first, and a third key or an unclear match never guesses.
- **Native AOT.** The host publishes to a few MB with no runtime to install. The settings app is WPF, which Native AOT cannot compile, so it ships self-contained (its own .NET runtime) instead; the always-on host stays small and the settings app needs nothing installed either. The installer (`installer/MoonLeap.iss`, Inno Setup, per user) puts both in `%LOCALAPPDATA%\Programs\MoonLeap`.

## Data on the user's machine

| Location | Content |
| --- | --- |
| `%APPDATA%\MoonLeap\settings.json` | Settings |
| `%APPDATA%\MoonLeap\learned-aliases.json` | Names you confirmed |
| `%APPDATA%\MoonLeap\contacts.json` | WhatsApp contacts: `{ "Mom": "+919812345678" }` |
| `%LOCALAPPDATA%\MoonLeap\models\` | Speech models installed from Settings |
| `%LOCALAPPDATA%\MoonLeap\` | `apps-cache.json`, `process-map.json`, `usage.json`, `hotwords.txt`, `bpe.vocab` |

None of it is uploaded.

## CI and release

| Workflow | When | What |
| --- | --- | --- |
| [`ci.yml`](../.github/workflows/ci.yml) | Pull requests and pushes to `main` | A plan job skips code jobs for documentation-only changes; otherwise builds the solution, runs the tests and does a Native AOT publish. Require the **CI result** check. |
| [`codeql.yml`](../.github/workflows/codeql.yml) | Pull requests, pushes to `main`, weekly | C# security analysis. |
| [`release.yml`](../.github/workflows/release.yml) | Tag `vX.Y.Z` | Tests, publishes the host and settings app and builds the installer (`installer/build.ps1`), zips, writes `SHA256SUMS.txt`, attests the build (public repository only) and attaches it to the GitHub release. |

Actions are pinned to commit SHAs and updated weekly by Dependabot.
