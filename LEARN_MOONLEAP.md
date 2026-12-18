# LEARN_MOONLEAP — a complete guided tour of the MoonLeap project

This document teaches you the whole project, from "what is it" down to "which Win32 call does what". It is based on reading the actual source, the docs (`docs/FINDINGS.md`, `docs/architecture.md`, `docs/models.md`, `REQUIREMENTS.md`, `CHANGELOG.md`), the installer and CI files, and the git history. Where a statement comes from a specific file, the file is named so you can open it and check.

Numbers in this file (line counts, test count) were last measured on 2026-12-17, on branch `phase-4-brains` (Phases 0–3 pushed, plus Phase 4: brains). Section 28 describes where the project is heading (the agent plan), and this file is updated at the end of every phase.

---

## Table of contents

1. [What MoonLeap is (and is not)](#1-what-moonleap-is-and-is-not)
2. [The 30-second mental model](#2-the-30-second-mental-model)
3. [Repository map: every folder and what it does](#3-repository-map)
4. [The five programs/projects and how they depend on each other](#4-the-projects-and-their-dependencies)
5. [The complete runtime workflow, step by step](#5-the-complete-runtime-workflow)
6. [Deep dive: the hotkey (Ctrl+Win)](#6-deep-dive-the-hotkey)
7. [Deep dive: recording audio](#7-deep-dive-recording-audio)
8. [Deep dive: speech to text](#8-deep-dive-speech-to-text)
9. [Deep dive: understanding the text (the NLU, no AI model)](#9-deep-dive-understanding-the-text)
10. [Deep dive: doing things on Windows (apps, windows, files, WhatsApp)](#10-deep-dive-doing-things-on-windows)
11. [Deep dive: the notch and the tray icon](#11-deep-dive-the-notch-and-the-tray-icon)
12. [**How clicking "Settings" opens a separate app**](#12-how-clicking-settings-opens-a-separate-app)
13. [Deep dive: the Settings app itself (WPF)](#13-deep-dive-the-settings-app-wpf)
14. [Settings as a file: how the two programs talk](#14-settings-as-a-file-how-the-two-programs-talk)
15. [Installing speech models from Settings](#15-installing-speech-models-from-settings)
16. [Safety design](#16-safety-design)
17. [Data stored on your PC](#17-data-stored-on-your-pc)
18. [How the project is built (SDK, projects, Native AOT)](#18-how-the-project-is-built)
19. [Tests](#19-tests)
20. [Tools, datasets and scripts](#20-tools-datasets-and-scripts)
21. [Installer, CI and release pipeline](#21-installer-ci-and-release-pipeline)
22. [History: how the project got to where it is](#22-history-from-the-first-commit-to-now)
23. [Bugs and lessons learned](#23-bugs-and-lessons-learned)
24. [Known limitations and open work](#24-known-limitations-and-open-work)
25. [How to run, build, test, debug yourself](#25-how-to-run-build-test-and-debug-yourself)
26. [Reading order if you want to study the code](#26-suggested-reading-order-for-the-code)
27. [Glossary](#27-glossary)
28. [**Where MoonLeap is going: the agent plan**](#28-where-moonleap-is-going-the-agent-plan)

---

## 1. What MoonLeap is (and is not)

**MoonLeap is a small voice assistant for Windows.** You hold **Ctrl+Win**, say something like "open Spotify" or "close Chrome" or "message Rahul on WhatsApp I'll be late", and release the keys. MoonLeap turns your speech into text, works out what you meant, and does it.

What makes it unusual:

| Property | How it is achieved |
| --- | --- |
| **Private** | Speech recognition runs on your PC with a downloaded model (NVIDIA Parakeet through sherpa-onnx). No audio is uploaded. (There is an optional cloud mode using Groq; it is off by default and uses your own API key.) |
| **Tiny and always on** | The always-running part (`MoonLeap.TrayHost`) is compiled with **Native AOT**, which produces a few-MB native `.exe` with no .NET runtime to install and about 0% idle CPU. |
| **No LLM** | Understanding is done by **rules and phonetic matching**, not a language model. That is why it is fast and predictable. |
| **Careful** | Destructive things (force-closing an app, sending a WhatsApp message) always ask for a yes first. |
| **Forgiving** | If speech recognition mishears an app name ("spot a fly"), a sound-based matcher and your usage history still find Spotify. |

What MoonLeap is **not** (yet): it is not a chatbot, it does not answer questions, and it does not do text-to-speech replies. It maps a spoken command to a fixed set of actions. You *call* it "Hey Moon": saying "hey moon, open chrome" (or "moonleap …") while holding Ctrl+Win works, because `TextNormalizer` strips that spoken prefix. There is **no always-on wake word**; the microphone opens only while you hold the keys. The planned agent features are in §28.

The original brief (`REQUIREMENTS.md`) also planned a later integration with the author's other project, **TidyWindow** (a WinUI 3 cleanup/update tool). That is **not built**; the base voice assistant came first.

The product name and the GitHub repo: `Cosmos-0118/MoonLeap`. License is "not decided yet"; `installer/EULA.txt` holds interim pre-release terms.

---

## 2. The 30-second mental model

```
You hold Ctrl+Win
      │
      ▼
[Keyboard hook] ──► [Chord state machine] ──► "Started"
      │
      ▼
[Microphone] records 16 kHz audio while keys are held
      │  (release keys)
      ▼
[Speech model: Parakeet] ──► text, e.g. "open spotify"
      │
      ▼
[Language understanding: rules]  ──► a structured command {verb: Open, target: Spotify}
      │
      ▼
[Safety check / ask yes-no if unsure]
      │
      ▼
[Windows actions: launch, focus, close window, type into WhatsApp ...]
      │
      ▼
[The notch at the top of the screen shows: Listening → Understanding → Opening Spotify → Done]
```

And in parallel there is a second program, **MoonLeap.Settings.exe**, a normal WPF window used to change options. The always-on program and the settings program are **separate processes** that communicate only through a JSON file.

---

## 3. Repository map

Top level of `D:\MoonLeap` (everything tracked by git is about 185 files, ~17.1k lines of C#/XAML counted by `wc`):

```
D:\MoonLeap
├── MoonLeap.slnx                 Solution file (new .slnx XML format). Lists every project.
├── global.json                Pins the .NET SDK (10.0.300, rollForward: latestFeature).
├── Directory.Build.props      Settings shared by all projects (see §18).
├── README.md                  Public-facing intro, install, usage.
├── REQUIREMENTS.md            The ORIGINAL brief given to a research agent (goals, perf targets).
├── CHANGELOG.md               Keep-a-Changelog style list of what was added/changed/fixed.
├── CONTRIBUTING.md            How to contribute.
├── CODE_OF_CONDUCT.md         Standard code of conduct.
├── SECURITY.md                How to report vulnerabilities, how to verify a download.
├── .editorconfig / .gitattributes / .gitignore
│
├── src/                       THE PRODUCT (five projects)
│   ├── MoonLeap.Core/                Pure logic. No Windows APIs. Fully unit-tested.
│   ├── MoonLeap.Platform.Windows/    Everything that talks to Windows (Win32, mic, windows, notch).
│   ├── MoonLeap.Speech/              Speech-to-text engines (local Parakeet, cloud Groq).
│   ├── MoonLeap.TrayHost/            The always-on executable (Native AOT). The "brain" that wires everything.
│   └── MoonLeap.Settings/            The WPF settings app (separate process).
│
├── tests/
│   └── MoonLeap.Core.Tests/      xUnit tests (1190 pass, no mic or model needed).
│
├── tools/                     Developer tools (not shipped to users)
│   ├── MoonLeap.Eval/                Compare speech models / settings on recordings.
│   ├── MoonLeap.UiPreview/           Render notch states to PNG without running the app.
│   ├── generate_command_dataset.py  Builds data/commands/utterances.jsonl.
│   └── label_corpus.py            Hand-label real recordings into a test set.
│
├── data/commands/utterances.jsonl   ~3,260 synthetic labelled commands ("open chrome" → {verb: open, target: chrome}).
│
├── docs/
│   ├── architecture.md        The map of how things fit together.
│   ├── FINDINGS.md            The "lab notebook": decisions, measurements, bugs, rejected ideas.
│   └── models.md              Speech models: sizes, RAM, where they come from, licenses.
│
├── installer/
│   ├── MoonLeap.iss              Inno Setup script (per-user installer).
│   ├── build.ps1              Publishes both programs and builds the installer.
│   └── EULA.txt               Interim license text shown by the installer.
│
└── .github/
    ├── workflows/ci.yml       Build + test + AOT publish on PRs and pushes.
    ├── workflows/codeql.yml   Security analysis.
    ├── workflows/release.yml  On a tag vX.Y.Z: test, publish, installer, zip, checksums, GitHub release.
    ├── dependabot.yml         Weekly updates of pinned GitHub Actions.
    ├── ISSUE_TEMPLATE/        Bug report / feature request forms.
    └── pull_request_template.md
```

You will also see `bin/` and `obj/` folders inside each project. Those are **build output** (created by `dotnet build`), they are not source, and git ignores them.

### 3.1 `src/MoonLeap.Core` — the pure logic

"Pure" means: it never calls Windows. Because of that you can unit-test it anywhere, and it can be reasoned about on its own. Sub-folders:

| Folder | Contents |
| --- | --- |
| `Input/` | `HotkeyChord.cs` — the **HotkeyChordMachine**, a state machine that decides when Ctrl+Win "starts", "releases" or "aborts". |
| `Audio/` | `PushToTalkRecorder` (decides when a recording starts/ends, pre-roll, release tail), `AudioFraming` (pads silence around clips, splits long audio at pauses), `SpeechEndpoint` (detects whether there is speech at all), `AudioGain` (optional boost), `CloudAudioPrep` (cleaning audio before cloud upload), `IAudioCapture` (interface for a mic). |
| `Nlu/` | The language understanding (see §9): `TextNormalizer`, `IntentParser` (+ `.Files`, `.Desktop` partials), `CommandParser` (+ `.Windows`), `AppMatcher`, `SoundMatcher`, `Phonetics` (+ embedded `cmudict.tsv.gz` pronunciation dictionary), `CommandInterpreter`, `ConfirmationParser`, `UsagePrior`, `AliasPolicy`, `ConfirmationCounter`, `ContactResolver`, `MessageText`, `ChatDictation`, `FileNames`, `SystemSettings` (allowlist of Windows settings pages), `CommandCatalog` + `CommandSearch` (the searchable "what can I say" guide), `ParseLabel`. |
| `Apps/` | `AppEntry` (an app you can name), `ProcessTree`, `SharedProcesses` (denylist of processes that must never be attributed to an app or killed on its behalf). |
| `Models/` | `ModelCatalog` (the four downloadable speech models with URLs + SHA-256), `ModelLocations` (where installed models are found). |
| `Settings/` | `MoonLeapSettings` — the settings object, its defaults, normalization/clamping, JSON (source-generated, AOT-safe). |
| `Ui/` | `NotchDirector` (decides what the notch shows when many things want it), `NotchStatus`/`NotchKind`, `NotchPolicy`. |
| `Contacts/` | `VcfParser` — reads phone-contact `.vcf` files for WhatsApp. |
| `Speech/` | `GroqApi` — the request/response shapes for the cloud engine. |
| `Safety/` | `SafetyGate` — the pure Allow / Confirm / Deny check every risky action passes (`ActionRecord`, `ActionKind`, `GateVerdict`). See §16. |

`MoonLeap.Core` references **nothing** (not even other MoonLeap projects). This is the bottom of the dependency pyramid.

### 3.2 `src/MoonLeap.Platform.Windows` — the Windows layer

Target `net10.0-windows`, uses **CsWin32** (a source generator that creates Win32 P/Invoke code from the names listed in `NativeMethods.txt`). Marked `IsAotCompatible`.

| Folder | What it does |
| --- | --- |
| `Input/` | `LowLevelHotkeyHook` (the global `WH_KEYBOARD_LL` hook), `KeyboardInjector` (synthetic key presses: Enter, Win+D, etc.). |
| `Audio/` | `WaveInCapture` (microphone via NAudio's WaveIn, 30 ms buffers), `WorkingSet` (hands the loaded model's memory back to Windows after use). |
| `Apps/` | The biggest area: `AppCatalog` + `AppIndexer` (list installed apps), `AppLauncher`, `AppTracker` + `ProcessMap` (learn which processes belong to which app), `RunningApps`, `WindowCloser`, `WindowFocuser`, `WindowState` (maximize/minimize/…), `StoreWindows` (UWP apps), `ExplorerWindows`, `ChromeSearch`, `WhatsAppBridge` (+`.Call`), `ContactStore`, `LearnedAliases`, `UsageStore`, `ElevatedHelper` (admin copy for closing elevated apps), `SettingsLauncher` (opens *Windows'* settings pages — not MoonLeap's own settings!), `ProcessInspector`, `AppProcesses`, `AppWindows`. |
| `Desktops/` | `DesktopApi` + `VirtualDesktops` — talks to the shell's virtual-desktop COM service in-process. |
| `Files/` | `FileCommands`, `ExplorerShell`, `ShellInterop` — open known folders, create folder/file, copy a path, open terminal "here". |
| `Settings/` | `SettingsStore` (reads/writes/watches `settings.json`), **`SettingsApp`** (launches MoonLeap.Settings.exe — see §12), `CloudKeyStore` (DPAPI-encrypted Groq key). |
| `Ui/` | `NotchWindow` (the native pill + tray icon), `NotchRenderer`, `GdiPlus`, `GdiText`, `BrandIcon` — drawing done with raw GDI/GDI+, no UI framework. |

### 3.3 `src/MoonLeap.Speech`

| File | Role |
| --- | --- |
| `ISpeechRecognizer.cs` | Interface: `Prepare()`, `TranscribeAsync(samples)`, `TryPreview(samples)`. |
| `ParakeetRecognizer.cs` | Local engine using **sherpa-onnx** (`OfflineRecognizer`, `nemo_transducer`). Loads lazily, unloads after idle. |
| `GroqRecognizer.cs` | Cloud engine: Groq's hosted Whisper over HTTPS. Uses the user's own key. |
| `EngineRecognizer.cs` | Chooses local vs cloud per utterance; falls back to local if cloud fails. |
| `SherpaStreamingRecognizer.cs` | An older streaming engine, kept for evaluation (first attempt was poor). |
| `SileroSpeechDetector.cs` + `Assets/silero_vad.onnx` | Silero voice-activity detection (VAD) used to trim silence before cloud upload. |
| `HotwordBuilder.cs` | Builds optional "hotword" lists (app/contact names) to bias the recognizer. Opt-in. |

### 3.4 `src/MoonLeap.TrayHost` — the always-on program

`Program.cs` is now a short entry point: it handles the command-line modes and the single-instance check, then runs **`MoonLeapHost`**, the conductor. Until 2026-12-16 all of that was one 1,612-line top-level `Program.cs`. It is now split by stage into partial files: `Host.cs` (shared state, start-up, the hotkey loop), `Host.Hear.cs` (speech to text, live preview), `Host.Route.cs` (`HandleAsync`, the command queue), `Host.Apps.cs` (`ExecuteAsync`, windows, force close, admin fallback), `Host.Desktops.cs`, `Host.Files.cs`, `Host.WhatsApp.cs`, `Host.Ask.cs` (`AskAsync`, answers, dictation) and `Host.Safety.cs` (`PassGateAsync`, which runs an action through `SafetyGate`, §16). `ParentConsole.cs` is a small helper (§18.4). `MoonLeap.TrayHost.csproj` is where **Native AOT** is switched on.

### 3.5 `src/MoonLeap.Settings` — the settings app

A WPF application (`WinExe`, `UseWPF`). Folders: `Controls/` (custom WPF controls), `Resources/` (XAML styles + light/dark palettes), `ViewModels/` (MVVM view models), `Models/ModelInstaller.cs` (downloads/verifies/unpacks speech models), `Assets/MoonLeap.ico`. Entry files: `App.xaml(.cs)`, `MainWindow.xaml(.cs)`, `app.manifest`.

---

## 4. The projects and their dependencies

```
                    ┌────────────────────┐
                    │   MoonLeap.TrayHost   │  (exe, Native AOT)
                    └─────────┬──────────┘
                 ┌────────────┴─────────────┐
                 ▼                          ▼
      ┌──────────────────┐        ┌──────────────────────┐
      │   MoonLeap.Speech   │        │ MoonLeap.Platform.Windows│
      └────────┬─────────┘        └──────────┬───────────┘
               │                             │
               └────────────┬────────────────┘
                            ▼
                     ┌─────────────┐
                     │ MoonLeap.Core  │   references nothing
                     └─────────────┘

   MoonLeap.Settings (exe, WPF)  ──►  MoonLeap.Core  +  MoonLeap.Platform.Windows
   (it does NOT reference TrayHost or Speech; it is launched as a separate process)
```

Rule from `docs/architecture.md`: *"Dependencies point one way: TrayHost → Speech / Platform.Windows → Core. Core references nothing."* This is deliberate: it keeps the decision-making logic testable and keeps Windows-specific code isolated.

Why is Settings a separate program from the tray host? Two reasons in the docs:

1. **WPF cannot be compiled with Native AOT.** If the always-on host included WPF it could not be a tiny AOT binary.
2. **Memory/CPU.** The always-on process should stay tiny; the heavy UI process exists only while you have settings open.

NuGet packages used (from the `.csproj` files):

| Package | Used by | Why |
| --- | --- | --- |
| `org.k2fsa.sherpa.onnx` 2.0.1 | Speech | ONNX-based speech recognition runtime (sherpa-onnx). |
| `Microsoft.Windows.CsWin32` | Platform.Windows | Generates Win32 API bindings from `NativeMethods.txt`. |
| `NAudio.WinMM` 3.3.0 | Platform.Windows | Microphone capture (`WaveIn`). |
| `System.Security.Cryptography.ProtectedData` 10.0.0 | Platform.Windows | DPAPI encryption of the cloud API key. |

---

## 5. The complete runtime workflow

This is the whole life of one voice command, in order, with the file that does each step. Open `src/MoonLeap.TrayHost/Host.cs` and its `Host.*.cs` parts alongside.

### Phase A — startup of `MoonLeap.TrayHost.exe`

1. `ParentConsole.Attach()` — if started from a terminal, attach to it so `Console.WriteLine` output is visible (the release build has no console window of its own, §18.4).
2. Special modes are checked first and may exit early:
   - `--list-running` — print running apps.
   - `--explorer` — print what File Explorer reports for the current folder/selection.
   - `--import-contacts file.vcf [--country 91]` — import phone contacts.
   - `--say "open chrome" [--dry]` — run a **typed** command (no mic).
   - an internal elevated-helper mode (`ElevatedHelper.RunIfHelperAsync`).
3. **Single-instance check.** A named mutex `Local\MoonLeap.TrayHost.SingleInstance` is taken. If it already exists, this second copy simply calls `SettingsApp.Open()` (opens the settings window) and exits. That is why **starting MoonLeap a second time opens Settings** instead of launching a second copy (a second copy would install a second global hotkey hook).
4. Load settings: `SettingsStore.OpenAndWatch()` — reads `%APPDATA%\MoonLeap\settings.json` (creating defaults on first run) and starts a file watcher.
5. Load memory/learning stores: `UsageStore` (what you open often), `LearnedAliases` (nicknames you confirmed), `ProcessMap` (which processes belong to which app), `ContactStore`.
6. Load the **app catalog**: read `apps-cache.json` (2–29 ms), then refresh in the background (`Get-StartApps` + registry). First ever run has no cache, so it indexes synchronously.
7. Build the recognizers: a `ParakeetRecognizer` (local), a `GroqRecognizer` (cloud), wrapped in `EngineRecognizer`. **The model is NOT loaded yet.**
8. Create the microphone (`WaveInCapture`), the `PushToTalkRecorder`, the `LowLevelHotkeyHook`, call `hook.Start()`.
9. Create the **notch window + tray icon** (`NotchWindow`), wire its events (open settings, pause, quit), show "MoonLeap is ready".
10. Start the three pipeline stages (below) and the main loop that reads hotkey signals.

### Phase B — the three independent stages

From the comments in `Host.cs`:

```
this loop     only starts and stops recordings, and never waits
HearAllAsync  turns each recording into text, in order, and routes it
RunCommands   runs the commands, in order (and may wait a long time on a question)
```

Why three? So a slow command (e.g. waiting 20 seconds for your "yes") can never make MoonLeap miss your next key press. They are connected by **channels** (`System.Threading.Channels`):

```
hook.Signals (ChordSignal)  ─►  main loop ─► talk.Begin()/End()  ─► talk.Utterances (channel)
talk.Utterances             ─►  HearAllAsync ─► HearAsync ─► EnqueueCommand ─► commands (channel)
commands                    ─►  RunCommandsAsync ─► HandleAsync
```

### Phase C — one press, step by step

1. **Press Ctrl+Win.** The hook thread sees the keys, the `HotkeyChordMachine` returns `Started`, the hook injects a harmless key tap (`0xE8`) so the Start menu won't open on release, and writes `ChordSignal.Started` to a channel.
2. **Main loop gets `Started`.** It checks: not paused/enabled; a speech model (or cloud key) exists, otherwise it shows "No speech model" in the notch and opens Settings → Speech (once per session). Then:
   - `recognizer.Prepare()` — starts loading the model in the background (about 1.3 s, overlapping with you speaking).
   - `talk.Begin()` — opens the microphone and starts recording.
   - `notch.StartListening()` — the notch grows and animates.
   - If **Live preview** is on, a loop re-decodes the latest ~8 s every ~0.7 s and shows the text live.
3. **Release the keys.** `Released` arrives. `talk.End()` — recording continues a little longer (at least the "release tail", up to 450 ms more) until the last word has ended, then the finished audio is published as an `Utterance`.
4. **`HearAsync`** takes the utterance:
   - Under 4000 samples (0.25 s) of speech → "Too short".
   - `SpeechEndpoint.HasSpeech` — if it is only steady room noise, skip the model (models invent words from pure noise).
   - Optional `AudioGain` boost (opt-in).
   - `recognizer.TranscribeAsync(audio)` — on the thread pool; produces text.
   - Debug audio can be saved (opt-in; Settings → Privacy).
   - Routing: first "is this message text I'm dictating?" (`HandledAsDictation`), then "is this the answer to an open question?" (`HandledAsAnswer`); a bare "yes" with no question is reported as "Nothing to answer"; otherwise the text goes into the `commands` channel.
5. **`RunCommandsAsync`** reads the channel and calls `HandleAsync(text)`.
6. **`HandleAsync`** (line ~161):
   - "send" for a typed WhatsApp draft?
   - waiting for a WhatsApp search name?
   - `IntentParser.Parse(text)` returns one of: `WebSearchIntent`, `WhatsAppMessageIntent`, `WhatsAppChatIntent`, `WhatsAppSearchIntent`, `WhatsAppCallIntent`, `WhatsAppComposeIntent`, `WhatsAppLooseIntent`, `WhatsAppGroupIntent`, `SystemSettingsIntent`, `DesktopIntent`, `FilesIntent`, `ShowDesktopIntent`, `AppIntent`, or nothing.
   - Each case checks the matching toggle in Settings (`Cfg().Commands.…`); if you turned it off, the notch says "X is off".
   - `AppIntent` goes to `HandleAppAsync` → `CommandInterpreter` → `ExecuteAsync` (open / close / quit / force-close / window state).
   - Nothing matched → maybe type it into an open WhatsApp chat, else "Not a command I know".
7. **The action runs** (§10) and the notch shows the result.

### Phase D — shutdown

Ctrl+C in a console, or **Quit** in the tray menu, cancels the token; the loop ends; the hook thread gets `WM_QUIT` and unhooks; the notch window and tray icon are removed.

---

## 6. Deep dive: the hotkey

**Problem:** Ctrl+Win is a *modifier-only chord*. The usual Win32 `RegisterHotKey` cannot register that.

**Solution (`LowLevelHotkeyHook.cs`):**

- `SetWindowsHookEx(WH_KEYBOARD_LL, …)` installs a *global low-level keyboard hook*. Windows calls our callback for every key press/release system-wide.
- The hook must live on a thread with a message loop. MoonLeap starts a dedicated thread (`MoonLeap.KeyboardHook`, STA, highest priority) that calls `GetMessage` in a loop. The comment says: "The hook is driven by this thread's message queue".
- The callback must return **fast** — Windows silently removes hooks that are slow. So it only updates the state machine and pushes a signal into an unbounded `Channel<ChordSignal>`.
- The callback **never swallows keys** (it always calls `CallNextHookEx`), so Win+E, Ctrl+C etc. keep working. The one exception: while a yes/no question is waiting, a bare **Y**, **N** or **Esc** is swallowed and used as the answer (unless Ctrl/Alt/Win is also held).
- **Start-menu suppression:** if you press and release Win alone, Windows opens the Start menu. At chord start MoonLeap injects a tap of the unassigned virtual key `0xE8`; Windows then sees Win was used in a combination, so it doesn't open Start. Injected keys are marked `LLKHF_INJECTED` and are ignored by the hook so MoonLeap doesn't react to itself.

**The state machine (`MoonLeap.Core/Input/HotkeyChord.cs`)** is pure code, tested in `HotkeyChordMachineTests`:

- Starts only when Ctrl and Win are both down and no other key was pressed while either was held (so Win+E or Ctrl+C never start it).
- A third key during the chord → **Aborted** (and the chord is "tainted" until both modifiers are released).
- Releasing either modifier → **Released**. Pressing it again starts the next recording — so you can keep Ctrl down and tap Win repeatedly for quick bursts.

---

## 7. Deep dive: recording audio

`WaveInCapture` (Platform.Windows) uses NAudio's `WaveIn` with 30 ms buffers, delivering **16 kHz mono float** samples. `PushToTalkRecorder` (Core, testable through the `IAudioCapture` interface) adds the "feel":

- **Pre-roll:** it keeps the microphone open for 3 s after a recording and while a question is waiting, and includes the ~300 ms *before* the press — so a quick "yes" or a fast follow-up starts instantly and doesn't lose its first syllable.
- **Release tail:** after you let go it keeps recording until the word being spoken has ended (minimum = the "release tail" setting, default 150 ms; maximum 450 ms more).
- **Level meter:** emits a level for the notch's mic animation.
- **`Abort()`** discards a recording (third key pressed).

Audio shaping before recognition (`AudioFraming`): **250 ms of silence is padded before and 400 ms after** each clip. Reason (from FINDINGS §10): push-to-talk audio starts and ends exactly on speech, and the model then dropped the last word ("Open" instead of "Open Chrome"). Audio longer than 10 s is split at pauses and decoded in pieces — this bounds memory and avoids instability on long clips.

---

## 8. Deep dive: speech to text

### 8.1 Local engine (default)

`ParakeetRecognizer`:

- Uses **sherpa-onnx** `OfflineRecognizer` with model type `nemo_transducer` and four files per model: `encoder.int8.onnx`, `decoder.int8.onnx`, `joiner.int8.onnx`, `tokens.txt`.
- **Lazy loading:** `Prepare()` is called when the hotkey goes down, loading the model in the background while you speak. `Load()` asks `_modelDir()` (a function) for the folder *each time*, so a model installed or chosen in Settings works without a restart.
- **Idle unload:** after a transcription an idle timer (Settings → "Unload after N minutes", default 5) disposes the model, freeing ~700 MB. Before first use MoonLeap takes ~50 MB.
- **Thread-safety:** a lock `_gate` guards the recognizer. `TryPreview` uses `Monitor.TryEnter` so a live preview never delays the real transcription.
- **Working-set trim:** 3 s after each transcription, `WorkingSet.Trim()` asks Windows to page the model out of physical RAM (measured: working set 925 MB → 1 MB; next decode ~103 ms instead of ~68 ms). The commit charge stays until the idle unload.

Models (`docs/models.md`; catalog in `MoonLeap.Core/Models/ModelCatalog.cs`):

| Model | Download | RAM loaded | Notes |
| --- | --- | --- | --- |
| Parakeet Unified 0.6B (`parakeet-unified`) | 478 MB | ~700 MB | Best in the author's tests, default under "Automatic". |
| Parakeet TDT 0.6B v2 | 460 MB | ~700 MB | Good English. |
| Parakeet TDT 0.6B v3 | 464 MB | ~700 MB | 25 languages, slightly worse in English. |
| Parakeet TDT 110M | 103 MB | ~190 MB | Low-memory; only with a close mic. |

"Automatic" order: unified → v2 → v3 → 110m (110m first on a PC with <6 GB RAM).

### 8.2 Cloud engine (optional)

`GroqRecognizer` sends audio to Groq's hosted Whisper (`whisper-large-v3-turbo` or `whisper-large-v3`) using **your own** API key. The key is encrypted with **Windows DPAPI** (current user) and saved to `%LOCALAPPDATA%\MoonLeap\cloud-key.bin`, never in `settings.json`. Audio is cleaned first (`CloudAudioPrep`: rumble filter, trim long silence using Silero VAD + a loudness check, even out level, 150 ms of silence each side). `EngineRecognizer` falls back to the local model for that utterance if the cloud call fails and a local model is installed. There is no live text in cloud mode.

### 8.3 Hotwords (opt-in, risky)

`HotwordBuilder` can bias the decoder toward your app and contact names (capped at 80 short lines, using BPE vocab + `modified_beam_search`). FINDINGS explains why it's off by default: it can change real words, and a boosted name that sounds like a verb ("Claude" vs "Close") stole the verb in 15 of 94 clips. So brand-word handling is done in the **matcher**, not the recognizer.

---

## 9. Deep dive: understanding the text

MoonLeap deliberately uses **no LLM**. Everything is in `MoonLeap.Core/Nlu`. The flow:

```
raw transcript
   │
   ▼ TextNormalizer      lowercase, strip fillers/politeness/lead-ins ("I want you to"),
   │                      join spelled letters ("v s code" → "vs code"), strip possessive 's
   ▼ IntentParser        FIRST: decides the broad intent (web search, WhatsApp message/chat/search/
   │                      call/compose/group, Windows settings page, virtual desktop, file/folder
   │                      command, show desktop, or "app command"). Works on the raw text so a
   │                      message body keeps its wording.
   ▼ CommandParser       for app commands: verb (Open/Close/Quit/ForceClose/Maximize/Minimize/
   │                      FullScreen/Restore/Move/Shrink) + target. Handles self-correction
   │                      ("open chrome, no wait, edge").
   ▼ AppMatcher /        finds which app you meant among installed or running apps
   │ SoundMatcher
   ▼ CommandInterpreter  decides: Execute / Confirm ("Did you mean …?") / NotFound / NotUnderstood
```

### 9.1 App matching (the clever part)

`AppMatcher.Rank` scores each candidate app name against what was heard:

- Score = a **blend of Jaro-Winkler and edit-distance similarity**, computed on both the spelling and a **consonant "skeleton"** (`Phonetics`: "claude" and "cloud" both → `kld`; "chrome" → `krm`), skeleton scores ×0.97.
- Skeletons shorter than 3 are discounted ×0.6 (so "what" and "with" don't match "Windows Firewall").
- Multi-token names weigh each token proportional to coverage (so "Microsoft Store" doesn't match "Microsoft Edge" just because of "Microsoft").
- `SoundMatcher` + the embedded **CMU Pronouncing Dictionary** (`cmudict.tsv.gz`) match by *how words sound*, so "spot a fly" → Spotify.
- `UsagePrior`: a small boost for apps you use recently/often (recency 0.12 / 0.08 / 0.04 + frequency up to 0.06), only for apps already scoring ≥ 0.5. This is what turns a misheard "close water" into WhatsApp.
- `AppEntry.Aliases` plus a built-in alias table cover common spoken forms ("vs code", "edge", "terminal", "chat gpt").
- **Windows settings pages** compete in the same ranking list (`SystemSettings.Entries`), so "open displacities" asks about *Display settings* instead of failing.

### 9.2 Thresholds (`CommandInterpreter`)

| Verb | Execute at | Lead over runner-up | Ask ("Did you mean") at |
| --- | --- | --- | --- |
| Open | 0.90 | 0.04 | 0.62 |
| Close | 0.80 | 0.08 | 0.64 |
| Quit | 0.90 | 0.04 | 0.70 |

**Open has two extra ways to run without asking** (`CommandInterpreter.cs`): a *clear* winner (score ≥ 0.80 and ≥ 0.12 ahead of the runner-up), and an app you use *habitually* (it has a usage prior, score ≥ 0.72 and ≥ 0.15 ahead). Opening the wrong app costs little, while a question for every mumbled "Chrome" costs a lot.

Close is more lenient because it can only choose from the dozen-or-so running apps, and `WM_CLOSE` still lets an app show a "save?" prompt.

### 9.3 Repairs and guards

- **Misheard verb:** `CommandParser.GuessVerbs` — if the first word isn't a verb, the rest is tried under open/close/quit; the verb that makes the target resolve wins, but only if it would run without asking.
- **Vague targets** ("this one", "it") are never looked up (`AliasPolicy.IsVague`).
- **Learning nicknames:** when you answer "yes" to "Did you mean Discord?", the phrase is remembered — but only on the **second identical confirmation** (`ConfirmationCounter`, `learned-pending.json`), and `AliasPolicy.IsLearnable` rejects verbs, pronouns, fillers and anything over 3 words.
- **Yes/No** (`ConfirmationParser`): answers up to ~4 words; longer is treated as a new command.

### 9.4 What commands exist

The "Command guide" page in Settings (data from `CommandCatalog`/`CommandSearch`) lists everything. Categories: open/close/quit/force-close apps; window control (maximize, minimize/hide, restore, full screen, "make it bigger"); virtual desktops (new, go to N, next/previous, move app to desktop N, open app on desktop); Windows settings & tools from a fixed allowlist ("open power plan", "device manager"); files & folders (open Downloads/Pictures/Recycle Bin/This PC, open in terminal, create folder/file, copy path); Chrome search; WhatsApp (open chat, message, search, call, typing into an open chat, "send"); "open MoonLeap settings" (opens this Settings app; plain "open settings" still means Windows Settings).

**Several commands in one breath.** `CommandSequence` (Core, tested) splits "open Notepad **then** force close Notepad" (also "and then", "after that", "afterwards") into separate commands that run one after another, each with its own questions. It only splits when every part is a real command, so a file name or a message that contains "then" is left alone. Since Phase 3 it also splits on a plain " and " when the right side starts with a command verb and both sides are commands on their own ("open Spotify and play Believer"), but never inside quotes, a message or text to type ("open Notepad and type salt and pepper" types "salt and pepper"), and never in app names such as "Command and Conquer".

### 9.5 Understanding everyday phrasing (Phase 3)

The parser stays local and rule-based (no model, no tokens), but now accepts the many ways people actually say things. `PhrasingVariantsTests` (144 cases) pins them down. Examples:

- **WhatsApp:** "Message Tarun on WhatsApp, like, “Hi, how are you?”" (the "like," and the quotes are dropped), "Go to WhatsApp and message Tarun …", "On WhatsApp, message …", "send a WhatsApp to Tarun saying …", "tell Tarun on WhatsApp that …", "let Priya know on WhatsApp that …", "WhatsApp Tarun hi how are you" (split at a usual opener such as hi, I'm, are you, call me), and casual lead-ins ("yo", "pls"). Contact names never keep words such as "on WhatsApp" or "a message", and a message that ends with "?" or "!" keeps it. "Message dad on WhatsApp" with no words still opens the chat and asks what to say.
- **Music** (`MediaIntent`, `PlayMusicIntent`): "pause the music", "next song", "previous song", "play some music", "turn it up", "mute" press the media keys (`Host.Media.cs`); "play Believer on Spotify" or "open Spotify and play Believer" opens Spotify's search and presses the "Play <title>" button of the best match through UI Automation (`SpotifyPlayer`, scored by `SongMatcher` in Core: exact title, then every word, then the title inside a request that also names the artist; never playlists or other songs), then checks that playback started. Tested live: "Believer" and "Shape of You by Ed Sheeran" both started in 2–3 s. "… on YouTube" opens YouTube's results; "play Valorant" opens an installed app or game of that name instead. Windows has one play/pause key, so "play" and "pause" toggle.
- **Noisy rooms** (`NoisyTranscript`, `NoisyTranscriptTests`): up to three noise words before a command verb are skipped ("the okay open Spotify", "hello hello open Chrome"), but only from a fixed list of filler words, so "don't open Spotify" or "I told him to open Spotify" is never acted on, and never into force close, kill, stop or a call ("so call me when you're free" in a chat stays talk; a pronoun is never a contact). Trailing "yeah / okay / please" after a command is dropped (never from message or dictated text). An echoed verb ("open open Spotify") counts once. Common mishearings are repaired only in command positions: "what's app / watts app / what's up" → WhatsApp ("go to what's app and message …"), "spotty fy / spot if I" → Spotify, "paws the music" → pause. Speech denoisers were measured earlier and made recognition worse (FINDINGS §10), so this is done on the words, not the audio.
- Harder requests (open-ended questions, things that need reading the screen) go to the brains in Phase 4 and later.

### 9.6 Brains: the understand fallback (Phase 4)

When the rules return nothing for a sentence (and it was not chat text to type), `Host.Brain.cs` asks a **brain** (a language model) to rewrite it as **one line of MoonLeap's own command language**: "bhai spotify pe believer chala do" → `play Believer on spotify`, "yaar notepad khol de" → `open notepad`, "WhatsApp pe mummy ko bol do main late hoon" → `message mummy on WhatsApp saying main late hoon`. That line is run through the same `IntentParser` and `SafetyGate` as spoken words, so a brain can never act directly. It is marked `ActionOrigin.Agent`, so closing an app asks first. A brain's rewrite may never type text (dictation stays something only the user starts), and guessed-verb matches do not count. The notch shows "Understood as: …". Measured with Gemma 4 E2B on Ollama on this PC: about 1.0–1.3 s per rewrite, about 390 prompt tokens and 2–9 reply tokens.

- **Core** (`src/MoonLeap.Core/Brain/`, tested): `BrainContracts` (`IBrain`, requests and replies, `BrainException`); `BrainCatalog` (providers, default addresses, safe-address rule: https, or http only to this PC); `BrainRouter` (Auto / Local only / Cloud only; cloud only if "Allow cloud brains" is on, the daily token limit is not used up and no privacy app is in front; a "local" server at another address counts as cloud); `CommandRewriter` (a fixed system prompt listing the command language, and a reply parser that fails closed: first line only, NONE, too long, destructive words such as kill / delete / shutdown, and anything that does not start like a known command are all refused); `TokenLedger` (cloud tokens per day, last 7 days).
- **`src/MoonLeap.Brain/`** (AOT-compatible, no SDKs): `OpenAiCompatBrain` (Ollama, LM Studio, llama.cpp server, Groq, OpenAI, OpenRouter, Google Gemini's OpenAI endpoint, any compatible server) and `AnthropicBrain` (Claude, `claude-haiku-5-5` by default), with SSE streaming, source-generated JSON, size caps, timeouts, and error messages that never contain the key. A key is refused over plain http unless the server is on this PC. Local servers are sent `reasoning_effort: "none"` so a thinking model such as Gemma answers in a few tokens instead of spending them all on thinking. 62 tests use a fake HTTP handler (no network).
- **Keys**: `BrainKeyVault` (Platform.Windows) keeps one DPAPI-encrypted file per provider in `%LOCALAPPDATA%\MoonLeap\keys\`; never in `settings.json`, never shown again (only a hint such as `gsk…abcd`). HTTP clients do not follow redirects, so a key cannot be carried to another host.
- **Settings → Brains**: on/off, the fallback switch, mode, "Allow cloud brains" (off by default), the local program (Ollama / LM Studio / llama.cpp), address and model with **Test**, the cloud provider with key, model and Test, privacy apps, the daily cloud limit and the wait time.
- **`MoonLeap.TrayHost --ask "say hi in 3 words" [--local|--cloud]`** prints which brain answered, local or cloud, the time and the tokens. `--say "…" --dry` shows the rewrite without doing anything.
- **Built-in brain** (`BrainProvider.BuiltIn`): `LocalBrainCatalog` (Core) pins the llama.cpp b13418 Vulkan engine (GitHub release digest) and three GGUF models (Hugging Face commit + LFS SHA-256). Settings → Brains installs them (`BrainInstaller`: resumable download, hash check, zip-slip guard, atomic move). `LocalBrainServer` (Platform.Windows) starts `llama-server.exe` hidden on a free loopback port with a per-launch API key (in the environment, not the command line), `--reasoning off`, inside a kill-on-close job object; retries on the CPU if the GPU load fails; stops after `BuiltInIdleMinutes`. A slow first load is not cancelled by a command's time limit.
- **Everyday English and Tanglish** (§9.5 style, local rules): `EverydayEnglish.Rewrite` and `TanglishRules.Rewrite` turn messy or Tamil-English phrasing into the forms the parser reads, only when the sentence as said fails, and never for negations, questions or statements (`EverydayEnglishTests`, `TanglishRulesTests`). "ah" inside a sentence is kept (a Tamil particle), and `CommandRewriter.WorthAsking` keeps negated sentences away from brains.
- Not yet: the native Gemini client and the ChatGPT-plan route through Codex.

---

## 10. Deep dive: doing things on Windows

All in `MoonLeap.Platform.Windows`.

### 10.1 Knowing what apps exist — `AppCatalog` / `AppIndexer`

Runs `Get-StartApps` (Start-menu apps incl. Store apps) and reads the registry (App Paths exe names, Uninstall publisher). Cached as `apps-cache.json` so startup is milliseconds; refreshed in the background.

### 10.2 Opening — `AppLauncher`, `WindowFocuser`

- If the app is **already running**, focus it (restore + `SetForegroundWindow`, with an Alt-tap fallback for Windows' foreground-lock rule) — it is not launched twice.
- Classic apps with a path: `Process.Start` with the exe.
- Store apps (id like `Package_hash!App`): activated through `IApplicationActivationManager`, the same API Windows uses.
- Else: `explorer.exe shell:AppsFolder\<id>`.
- "Opened" is reported only when a **window actually appears**.
- `AppTracker` then watches new processes for ~20 s (6 s for typed commands) and records them in `ProcessMap` so later "close X" works even when the process name differs from the app name. Recent commits ("improved process attribution") track the process Windows started and attribute only its tree, instead of everything that started in that window of time.

### 10.3 Closing — the hard part

1. `RunningApps.Snapshot` lists running things as app entries, linking processes to installed apps by Store package folder, alias, learned map or name prefix (so `WhatsApp.Root` → "WhatsApp").
2. `WindowCloser.CloseAsync` posts **`WM_CLOSE`** to the app's visible windows and descendant processes' windows (via a Toolhelp snapshot tree). It reports: windows left (maybe a save prompt), app hung (suggest force close), admin-blocked (`ERROR_ACCESS_DENIED`), background processes left.
3. **Quit** also closes hidden windows and then asks to force-end what's left.
4. **ForceKill** kills the process tree — **only after a yes**.
5. Special targets: Store/UWP apps (windows owned by `ApplicationFrameHost`, ids `uwp:<hwnd>`), **File Explorer** (never kill `explorer.exe` — it also hosts the taskbar; Explorer is represented by its `CabinetWClass` windows), multi-process apps (`procs:a|b|c`).
6. Elevated (admin) apps can't be closed by a normal-user process; `ElevatedHelper` can run a one-shot elevated copy of the host after you agree.

### 10.4 Window state and desktops

`WindowState` (maximize/minimize/restore/full screen — F11 in browsers, Win+Shift+Enter for Store apps), `VirtualDesktops` + `DesktopApi` (calls the shell's virtual-desktop service; requires Windows 11 22H2+; no admin, no injected shortcuts).

### 10.5 Files — `FileCommands`, `ExplorerShell`

Reads File Explorer's own window list to know "the folder in front" and the selection, then runs actions like the right-click menu would. By design it **never deletes, renames, moves or replaces anything** and never runs a selected program.

### 10.6 Chrome and WhatsApp

- `ChromeSearch` opens a search URL in Chrome specifically.
- WhatsApp has no official personal API, so MoonLeap uses the **`whatsapp://send?phone=…&text=…`** URI to *pre-fill* a message and then **sends only after you say yes** (or press Y). `WhatsAppBridge` can also type into the search box and (in `.Call`) start voice/video calls via UI automation, only when WhatsApp is the foreground window.
- **WhatsApp Web.** Settings → Commands → **Use WhatsApp in**: *Automatic* (a WhatsApp Web tab already open in Chrome is used; otherwise the desktop app; WhatsApp Web if no app is installed), *Desktop app*, or *WhatsApp Web (Chrome)* (`CommandSettings.WhatsAppMode`). In web mode `WhatsAppWeb` (Platform.Windows) brings forward the WhatsApp Web tab you already have open: it reads Chrome's tab strips through UI Automation (`Automation/RawUia.cs`, raw vtable calls because the AOT host has .NET's built-in COM switched off), prefers a tab showing unread counts such as "(112) WhatsApp", selects it and brings its window forward. A tab that says "WhatsApp is open in another window" gets its **Use here** button pressed. `MoonLeap.TrayHost --whatsapp-tabs` lists the WhatsApp tabs it can see without touching anything. Only when there is none does it open https://web.whatsapp.com/ (a second WhatsApp tab would only say "WhatsApp is open in another window"), and never a second time within 30 seconds, opens a saved number with `web.whatsapp.com/send?phone=…&text=…`, and finds a name by putting the focus in WhatsApp's search box through UI Automation, then Enter on the top result. **Keys are typed only after UI Automation confirms which box has the focus** (the search box, or the open chat's message box "Type a message to Dad"), so a search can never land in a chat; the message box's name also tells which chat really opened, and the yes/no question names that chat. (The keyboard shortcut Ctrl+Alt+/ was tried first and did not focus the search on 2026-12-17: the words went into the open chat's box instead, unsent.) The host's `Wa*` helpers (`Host.WhatsApp.cs`) send each step to the app or to the web. Sending still waits for your yes. Calls are app-only: in web mode MoonLeap says "Calls need the WhatsApp app".
- Contact names come from `contacts.json` or `--import-contacts file.vcf` (`VcfParser` → `ContactStore`), matched by sound via `ContactResolver`.

### 10.7 Voice confirmation — `AskAsync`

`AskAsync` creates a `TaskCompletionSource<bool>`, shows the question in the notch, and waits up to 20 s (configurable) for either a spoken yes/no (routed by `HandledAsAnswer`) or a key press (Y / N / Esc via the hook's answer capture). Commands run strictly one at a time, so your "yes" is never parsed as a second command.

### 10.8 Dictation (Phase 3)

Hold **Right Alt**, speak, let go: the words are typed where the cursor is. Or hold Ctrl+Win and say **"type …"** (also "dictate …", "write …"). Settings → Dictation turns it off, chooses the key (Right Alt or off), the style, filler removal and spoken punctuation, and holds three lists: a style per app, snippets and custom words.

- **The key** (`HoldKeyMachine`, Core, tested; fed by `LowLevelHotkeyHook`): starts only when Right Alt goes down with no other key held, and a tap of an unassigned key is sent at once so letting go of Alt does not open the app's menu bar. Any other key while it is held cancels it, so AltGr typing on non-US layouts (AltGr+E = €) passes through untouched; Windows' fake left Ctrl that comes with AltGr is ignored. A key-up that was missed (released on a secure desktop) is forgotten from the real key state.
- **The words** (`DictationFormatter`, Core, tested): "send it" / "enter" press Enter; "scratch that" removes the last dictation (same window, within 2 minutes); otherwise snippets, custom words, filler removal ("um", "uh"), spoken punctuation ("comma", "full stop", "question mark", "new line", "new paragraph"; "period" stays a word after "trial", "grace", "notice" …) and the style: Default (capitals and punctuation) or Chill (lowercase, little punctuation), chosen per app by program name. A second dictation within 30 s in the same window continues with a space.
- **Typing safely** (`DictationTyper`, Platform.Windows): only into the window that was in front when the key went down, only into an edit box or a writable document (a web page that just has the focus says it is read-only, so its keyboard shortcuts are never triggered), never into a password field (UI Automation's IsPassword and Win32's ES_PASSWORD). Keys already sent cannot be recalled, so the text goes one character at a time with the full check before each one and a 2 ms pause after it: a focus change half-way stops it within a character. About 100 characters a second. Unicode key events, so the clipboard is never touched and every keyboard layout works. New lines are Shift+Enter, which never sends in chat apps.
- **Tested live** (in a test window MoonLeap's tests start themselves): normal, multi-line and rich text boxes typed correctly (including accents and emoji); a password box, a read-only box and a focused button were refused; with the focus jumping to a password box after 5 to 80 characters, nothing reached it in any run. Holding the real Right Alt cannot be tested by a script, because the hook ignores injected keys on purpose.

---

## 11. Deep dive: the notch and the tray icon

`NotchWindow.cs` (395 lines) is a **native window drawn with GDI/GDI+**, no WPF/WinForms:

- Created with extended styles `WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT` — a per-pixel-alpha, always-on-top, click-through, never-focus-stealing, taskbar-hidden window at the top centre of the screen.
- Runs on its **own thread** with its own message loop (`MoonLeap.Notch`).
- Rendering: `NotchRenderer` draws into an off-screen DIB, `UpdateLayeredWindow` pushes it to screen with alpha. At rest it is a tiny pill and **no timer is running** (0% CPU); an animation timer (16 ms frames) runs only while it is animating.
- It also owns the **tray icon** via `Shell_NotifyIcon(NIM_ADD …)`. On `WM_LBUTTONUP` over the tray icon it raises `SettingsRequested`; on right-click it shows a popup menu (`TrackPopupMenu`) with **Settings / Pause / Quit**. It re-adds the icon if Explorer restarts (`TaskbarCreated` message).
- **Can't find the tray icon?** Windows 11 hides new tray icons: click the **^** (Show hidden icons) arrow at the right of the taskbar, and drag the MoonLeap icon onto the taskbar to keep it visible. Or just say **"open MoonLeap settings"**, or run `MoonLeap.Settings.exe`.
- `NotchDirector` (Core, tested) arbitrates what is shown when a held key, a running command and an open question all want the notch. `NotchPolicy` formats text for display (e.g. `TailForDisplay`).
- `tools/MoonLeap.UiPreview` renders every notch state to PNG so UI can be reviewed without running the app.

States (`NotchKind`): Idle (resting pill), Listening (mic open, live transcript), Thinking (turning speech into a command), Working (an action is running), Success, Warning, Error, Question (a yes/no is waiting).

### 11.1 The Moon companion (Phase 2)

A small glowing crescent moon that floats just below and to the right of the mouse pointer while MoonLeap is busy, and hides when it is idle. The notch stays the text status strip; the Moon is the "face" that later phases fly to whatever MoonLeap is pointing at or clicking.

- **States** (`CompanionState`, chosen by `CompanionDirector` from the notch kind): Listening (blue rings that grow with your voice), Thinking (violet, small orbiting sparks), Working (blue, a short trail while it flies), Paused (amber moon), Error (red, one shake), Done (green, a tick badge, lingers 1.6 s), Idle (fades out in 0.25 s). A label bubble beside it types itself out (at most 32 characters); it flips to the left near the right edge of the screen.
- **Flight** (`CompanionMotion` / `CompanionFlight`, pure Core, tested): a curved arc whose height is `min(distance × 0.2, 80)` px and whose duration is `clamp(distance / 800, 0.6, 1.4)` s, smoothstep easing, a small scale pulse, and the crescent turns its back to the direction of travel. These constants come from Clicky (MIT, credited in `THIRD_PARTY_NOTICES.md`); the art is original.
- **Window** (`Platform.Windows/Ui/CompanionWindow.cs`): the same recipe as the notch: layered, topmost, tool window, `WS_EX_NOACTIVATE | WS_EX_TRANSPARENT` (it never takes the focus and clicks go through it), its own thread, per-monitor DPI. A 16 ms frame timer runs only while it animates, a 33 ms follow timer only while it is visible; at rest no timer runs. It stays hidden while a full-screen app or presentation is in front (`SHQueryUserNotificationState`). `CompanionRenderer` draws it with GDI+.
- **Wiring:** `CompanionTee` (TrayHost) sends every notch update to both the notch and the Moon, so no host code had to change. If the Moon cannot start, the notch works alone.
- **Settings → Companion:** on/off, size (Small / Medium / Large), "Follow the pointer" or "Stay in the corner", and motion on/off. Saved as the `companion` section of `settings.json`; older files get the defaults.
- **Try it:** `MoonLeap.TrayHost.exe --companion-demo` (about 20 s) cycles every state, flies to the four screen corners and to the real Start button (found through UI Automation), and then prints whether the window in front ever changed and whether clicks passed through the Moon. `--off`, `--corner`, `--small` / `--large` and `--no-motion` try the Settings choices without changing `settings.json` (with `--off` it checks that the Moon never appears). `tools/MoonLeap.UiPreview --companion <folder>` renders every state on dark and light backgrounds.

### 11.2 The MoonLeap icon

`BrandIcon.cs` draws the mark: a blue rounded tile with a deeper blue swell at the bottom right, a warm cream crescent and a small white four-point spark. It is used for the tray icon at runtime and written to `src/MoonLeap.Settings/Assets/MoonLeap.ico` (16 to 256 px, PNG frames) by `tools/MoonLeap.UiPreview --icon <file>`; that `.ico` is the app icon of both programs and of the installer. The Settings app draws the same mark in XAML (`Resources/Brand.xaml`); keep the two in sync.

---

## 12. How clicking "Settings" opens a separate app

You asked exactly this: *"when I click on the settings folder it's getting opened as some app, how is it doing it?"* (Note: there is a `MoonLeap.Settings` **folder** in `src/` — that's the source code — and a **program** `MoonLeap.Settings.exe` built from it. The tray icon launches the program, not the folder.)

The chain, end to end:

```
Tray icon click (or right-click → Settings)
   │  NotchWindow.WindowProc handles WM_TRAY → WM_LBUTTONUP
   ▼
NotchWindow raises event  SettingsRequested
   │  (Host.cs wired:  window.SettingsRequested += () => SettingsApp.Open() )
   ▼
SettingsApp.Open(page?)                       src/MoonLeap.Platform.Windows/Settings/SettingsApp.cs
   │  1. FindExe(): look for MoonLeap.Settings.exe in AppContext.BaseDirectory (next to the host).
   │     If not there (running from source), walk up parent folders looking for
   │     src/MoonLeap.Settings/bin and take the NEWEST MoonLeap.Settings.exe under it.
   │  2. new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = exe's folder }
   │  3. add args:  --host <path of the running tray host>   and optionally  --page <Speech>
   │  4. Process.Start(info)
   ▼
MoonLeap.Settings.exe  starts  (a WPF app, OutputType WinExe)
   │  App.OnStartup (App.xaml.cs):
   │   - creates a named Mutex  "Local\MoonLeap.Settings.SingleInstance"
   │   - if the mutex already exists → another settings window is open →
   │     signal the named event "Local\MoonLeap.Settings.Show" and Shutdown()
   │   - else create MainWindow(page), apply theme, window.Show()
   │   - a background thread waits on the "Show" event; each time it fires it calls
   │     window.BringToFront()
   ▼
You see the Settings window.
```

Key ideas to take away:

1. **It really is a different program.** `MoonLeap.Settings.exe` is built from `src/MoonLeap.Settings` (a WPF project). The tray host only *starts it as a child process*. That is the same as double-clicking the exe.
2. **Where the exe is found:** installed → next to `MoonLeap.TrayHost.exe` (the installer puts both in `%LOCALAPPDATA%\Programs\MoonLeap`). In development → under `src/MoonLeap.Settings/bin/...`. That is why the README says "build everything first (`dotnet build MoonLeap.slnx`) so `MoonLeap.Settings.exe` exists". If it's missing the notch shows "Settings unavailable — Build MoonLeap.Settings first".
3. **Only one settings window.** The mutex + event pair means clicking Settings again just brings the existing window forward.
4. **`--page`:** when you press the hotkey with no model installed, the host calls `SettingsApp.Open("Speech")`; `MainWindow` finds the nav page whose title starts with "Speech" and selects it.
5. **`--host`:** the host passes its own exe path, but as of this commit nothing in `src/MoonLeap.Settings` reads it (a `grep` finds no use) — it is groundwork, currently unused.
6. **Starting `MoonLeap.TrayHost.exe` a second time** (Start menu shortcut, sign-in launch) also ends up in `SettingsApp.Open()`, thanks to the single-instance mutex check in Program.cs.
7. **Two different "settings" meanings in the code!** `SettingsLauncher` (in `Platform.Windows/Apps`) opens *Windows'* own pages like "Display settings" via `ms-settings:` URIs — used by the voice command "open display settings". `SettingsApp` opens *MoonLeap's* settings window. Don't confuse them.

Also the settings program has a hidden developer mode: `MoonLeap.Settings.exe --screenshots <dir> [--size 600x640] [--query "…"]` renders every page to PNG and exits (no mutex, no window shown).

---

## 13. Deep dive: the Settings app itself (WPF)

**WPF** (Windows Presentation Foundation) builds UI from **XAML** (declarative XML) plus C# "code-behind". MoonLeap uses the **MVVM** pattern: XAML binds to a **ViewModel** object, so UI logic lives in testable C#, not in the window.

| File | Role |
| --- | --- |
| `MoonLeap.Settings.csproj` | `OutputType=WinExe`, `UseWPF`, `net10.0-windows`, icon + manifest; references Core and Platform.Windows. `ThemeMode` (Windows 11 Fluent look) is still experimental so `WPF0001` is suppressed. |
| `App.xaml(.cs)` | Application start (single instance, theme switching, `--screenshots` mode). `ThemeManager` swaps the palette dictionaries `Theme.Light.xaml` / `Theme.Dark.xaml` and sets `ThemeMode`; follows the Windows light/dark preference via the registry key `AppsUseLightTheme`. |
| `MainWindow.xaml` (780 lines) | The whole UI: a left navigation list and the pages **General, Notch, Companion, Dictation, Speech, Commands, Command guide, Privacy & data, About** (page list is `SettingsViewModel.Pages`). Pages show/hide through `EqualsToVisibilityConverter`. |
| `MainWindow.xaml.cs` | Sizing to the screen (`FitToScreen`), responsive layout: below 880 px width the sidebar collapses to an icon rail; `CaptureAllPages` for screenshots. |
| `ViewModels/SettingsViewModel.cs` | Properties bound to each control. Setting a property updates the `MoonLeapSettings` object and **saves** `settings.json`. Also handles model install/uninstall commands, cloud key entry, theme. |
| `ViewModels/GuideViewModel.cs` | The searchable Command guide (uses `CommandCatalog`/`CommandSearchIndex` from Core). |
| `ViewModels/ModelItem.cs` | One row in the speech-model list (installed? progress? button state). |
| `Models/ModelInstaller.cs` | Downloads, verifies and installs models (§15). |
| `Controls/` | Reusable controls: `SettingRow`, `AdaptiveGrid`, `Tiles`. |
| `Resources/` | `Controls.xaml` (styles), `Brand.xaml`, two theme palettes. |

---

## 14. Settings as a file: how the two programs talk

The tray host and the settings app **share no memory and have no IPC channel**. Their only link is a JSON file: `%APPDATA%\MoonLeap\settings.json`.

- **Settings app writes:** `SettingsStore.Save` writes to `settings.json.tmp` then `File.Move(..., overwrite: true)` — an **atomic replace**, so the host can never read a half-written file.
- **Host watches:** `SettingsStore.OpenAndWatch` creates a `FileSystemWatcher`. Editors and atomic saves fire several events, so a 150 ms **debounce timer** waits for the burst to end, reloads, compares JSON with the last version, and only raises `Changed` if it really differs. Files are read with `FileShare.ReadWrite | FileShare.Delete` so reading never blocks the writer.
- **Host reacts live:** in `Host.cs` (`StartNotch`), `settingsStore.Changed` updates pause state and calls `window.Reconfigure()` (notch size/idle style etc.). Command toggles are read via `Cfg()` at the moment each command runs, so they apply immediately. Some options (speech model choice is read each load; hotwords/unload time) apply at the next model load or start.
- **Tray "Pause":** implemented as editing `General.Enabled` in the same file, so the tray menu and Settings always agree.
- **Robustness:** `MoonLeapSettings.Normalize()` clamps values to the ranges the UI offers, so a hand-edited file can't break the app; a damaged file falls back to defaults. JSON uses a **source-generated serializer context** (`MoonLeapSettingsJson`) because Native AOT forbids reflection-based JSON.

Settings sections (`MoonLeapSettings`): **General** (Enabled, ReleaseTailMs, Theme), **Notch** (visibility, idle style, transcript/actions/mic level, result seconds, animations, size, display), **Speech** (engine local/cloud, cloud model, model choice, live preview, hotwords, quiet-audio boost, unload minutes), **Commands** (per-feature toggles, voice answers, answer timeout, learn nicknames, prefer frequent apps), **Privacy** (debug audio off/last/all, remember usage).

---

## 15. Installing speech models from Settings

Models are huge (about 103–640 MB), so they are not shipped. `ModelInstaller.InstallAsync`:

1. Download the `.tar.bz2` from the sherpa-onnx `asr-models` GitHub release with `HttpClient` (progress reported, cancel supported).
2. Compute **SHA-256** and compare it with the hash pinned in `ModelCatalog`; mismatch → discard.
3. Unpack with Windows' own **`tar.exe`** (`-xjf`, taken from `System32`, not PATH). No compression library needed.
4. Move the folder to `%LOCALAPPDATA%\MoonLeap\models\<id>` (any existing one is moved aside first).
5. Work in a temporary folder so Cancel leaves nothing behind.

Uninstall renames the folder first — Windows refuses to rename a folder with an open file, so a model MoonLeap currently has loaded is never half-deleted. The host never touches the network; **only** the Settings app does, and only when you press Install.

`ModelLocations.Find` also looks for a `models` folder next to the exe or in any parent (for source checkouts or hand-copied models).

---

## 16. Safety design

From `docs/FINDINGS.md` §5 ("do not weaken") and the code:

- **Allowlist only.** MoonLeap can only launch apps from the catalog and Windows pages from `SystemSettings.All`. It can't run arbitrary commands.
- **Force-close and sending messages always ask first.** A third key or unclear match never guesses.
- **`SharedProcesses` denylist** (git, node, python, mmc, explorer, powershell, conhost, …) is never attributed to an app, never recorded in the process map and never killed on an app's behalf. (A past bug learned `node` as "Cursor"; a by-name kill could have ended every `node`.)
- **Never close `explorer.exe`** (it hosts the taskbar and desktop).
- **WhatsApp messages are pre-filled, never auto-sent.**
- **File commands never delete/rename/move/replace.**
- **Audio stays in memory** (except the opt-in debug WAV). No cloud calls unless you choose Cloud.
- **Cloud key** is DPAPI-encrypted, per-Windows-account.
- **`AliasPolicy`** stops nonsense nicknames ("it", verbs) from being learned.

### 16.1 The `SafetyGate` (Phase 1, 2026-12-17)

`src/MoonLeap.Core/Safety/SafetyGate.cs` is a pure class (no Windows calls): `SafetyGate.Evaluate(ActionRecord) -> GateVerdict`, where the verdict is **Allow**, **Confirm** or **Deny** plus a reason. An `ActionRecord` holds `Kind`, `Target`, `Detail`, `Origin` (Reflex / Agent / Skill / Remote), `Mode` (DryRun / Drive / Background), `TargetIsPassword` and `Name`. `ActionKind` covers OpenApp, CloseApp, QuitApp, EndBackground, ForceClose, CloseAsAdministrator, WindowChange, VirtualDesktop, OpenPlace, CreateFileOrFolder, DeleteFile, SendMessage, PlaceCall, TypeText, PressKeys, Click and ReadField. Helpers: `KindOf(CommandVerb)`, `IsProtected`, `NeverForceEnd`, `IsRisky`.

| Action | Verdict |
| --- | --- |
| Blank/null target, unknown enum value | **Deny** (fail closed) |
| Type / read / click / press on a password field | **Deny** |
| `DeleteFile` | **Deny**, always |
| Force close / end background | **Deny** for Windows processes (explorer, dwm, csrss, winlogon, lsass, svchost, … and MoonLeap itself), File Explorer windows (`explorerwin:`) and `SharedProcesses` (node, git, python, …); otherwise **Confirm** |
| Close / quit | **Deny** for protected Windows processes; **Allow** from the reflex layer (closing File Explorer windows stays allowed); **Confirm** from Agent / Skill / Remote |
| Close as administrator | **Confirm** (**Deny** if protected) |
| Send message, place call | **Confirm** |
| Shift+Delete and system shortcuts (Win key, Ctrl+Alt+Del, Ctrl+Shift+Esc, Alt+F4, Alt+Tab) | **Confirm** in Drive, **Deny** in Background |
| Agent click on a risky label (send, pay, buy, order, delete, submit, sign in, install, allow, call, …; whole words only) | **Confirm** |
| Create file or folder, not from the reflex layer | **Confirm** |

**Wiring in the tray host.** `Host.Safety.cs` adds `PassGateAsync(action, question)`: Deny prints "Refused: …" in the console and shows "Not allowed" in the notch; Confirm asks through `AskAsync` (§10.7); Allow goes ahead. It guards force close, end background processes, close as administrator, WhatsApp send and WhatsApp call. `ExecuteAsync` refuses denied app commands before anything starts, and dry runs print `(dry run) safety gate for X: allow / ask first (...) / refuse (...)`.

**Behaviour change:** "force close file explorer" is now refused up front (before, it asked first and then said it couldn't).

**Live checks (2026-12-17, real console, answers typed as keystrokes):** "force close notepad" + N: not closed; + Y: "force closed Notepad", process gone. "open notepad then force close notepad" + Y: opened, asked, closed, gone after 2 s. "force close file explorer": "Refused: …" with no question, explorer still running. In typed mode with no console, a question answers "no" by itself (fail closed); by design there is no auto-yes switch.

---

## 17. Data stored on your PC

| Location | Content |
| --- | --- |
| `%APPDATA%\MoonLeap\settings.json` | Settings |
| `%APPDATA%\MoonLeap\learned-aliases.json` (+ `learned-pending.json`, `learned-contact-aliases.json`, `learned-contact-pending.json`) | Nicknames you confirmed |
| `%APPDATA%\MoonLeap\contacts.json` | WhatsApp contacts, e.g. `{ "Mom": "+919812345678" }` |
| `%LOCALAPPDATA%\MoonLeap\models\` | Installed speech models |
| `%LOCALAPPDATA%\MoonLeap\apps-cache.json` | Installed-app catalog cache |
| `%LOCALAPPDATA%\MoonLeap\process-map.json` | Which processes belong to which app |
| `%LOCALAPPDATA%\MoonLeap\usage.json`, `contact-usage.json` | What you use most |
| `%LOCALAPPDATA%\MoonLeap\models\<id>\hotwords.txt`, `bpe.vocab` | Generated inside the model's folder when hotwords are on |
| `%LOCALAPPDATA%\MoonLeap\cloud-key.bin` | DPAPI-encrypted Groq key |
| `%LOCALAPPDATA%\MoonLeap\keys\brain-<provider>.bin` | DPAPI-encrypted brain API keys, one per provider |
| `%LOCALAPPDATA%\MoonLeap\brain-usage.json` | Cloud brain tokens used per day (last 7 days) |
| `%LOCALAPPDATA%\MoonLeap\corpus\` | Only if debug audio = All |

Roaming (`%APPDATA%`) holds things you might want to move between PCs; local (`%LOCALAPPDATA%`) holds caches and big files.

**Upgrading from Daxon:** before 2026-12-16 these folders were named `Daxon`. On start-up, both the host and the Settings app call `LegacyDataMigration.MigrateFromDaxon()` (`Platform.Windows/Settings/LegacyDataMigration.cs`), which moves your speech models, settings and learned data across once. It never overwrites something you changed under the new name; it only replaces default `settings.json` and empty `contacts.json` files that a fresh start wrote. Anything it can't move stays in the old `Daxon` folder.

---

## 18. How the project is built

### 18.1 Tooling

- **.NET 10 SDK.** `global.json` pins `10.0.300` with `rollForward: latestFeature` (so a 10.0.4xx SDK works — the one installed in this session is 10.0.404).
- **Solution:** `MoonLeap.slnx` (the new XML solution format) lists: 5 `src` projects, 1 test project, 2 tools.
- **`Directory.Build.props`** (applies to every project): `Nullable=enable`, `ImplicitUsings=enable`, **`TreatWarningsAsErrors=true`**, `Deterministic=true`. So *any compiler warning fails the build* — a strict code-quality gate (the build in this session succeeded with 0 warnings, 0 errors).

### 18.2 Target frameworks

| Project | TFM | Why |
| --- | --- | --- |
| Core, Speech, Tests, Eval | `net10.0` | Portable. |
| Platform.Windows, Settings, TrayHost, UiPreview | `net10.0-windows` | Use Windows-only APIs. |

### 18.3 CsWin32 (how Win32 calls are written)

`MoonLeap.Platform.Windows/NativeMethods.txt` lists the Win32 functions/structs needed (e.g. `SetWindowsHookEx`, `EnumWindows`, `PostMessage`, `Shell_NotifyIcon`, `UpdateLayeredWindow`). The `Microsoft.Windows.CsWin32` **source generator** reads that list at build time and writes type-safe C# P/Invoke wrappers into a `PInvoke` class and `Windows.Win32.*` types. Gotchas recorded in FINDINGS: inside the namespace `MoonLeap.Platform.Windows`, `Windows.Win32` is ambiguous so code writes `global::Windows.Win32…`; `SetWindowsHookEx` returns a raw `HHOOK` so unhooking is manual; Toolhelp needs `Process32FirstW/NextW`.

### 18.4 Native AOT and the "GUI host" trick

`MoonLeap.TrayHost.csproj`:

```xml
<OutputType>Exe</OutputType>
<OutputType Condition="'$(MoonLeapGuiHost)' == 'true'">WinExe</OutputType>
<PublishAot>true</PublishAot>
<InvariantGlobalization>true</InvariantGlobalization>
```

- **`PublishAot`** compiles C# ahead-of-time to a real native exe (no JIT, no runtime to install, ~3.5 MB, fast start, low memory). That's why code avoids reflection (source-generated JSON, `IsAotCompatible`, CsWin32 instead of COM interop reflection).
- **Console vs GUI.** During development the host is an `Exe` (console) so `dotnet run` shows output and you can answer y/n typed prompts. For release, `installer/build.ps1` passes `-p:MoonLeapGuiHost=true`, making it a `WinExe` (no console window at sign-in). `ParentConsole.Attach()` calls `AttachConsole(ATTACH_PARENT_PROCESS)` so when you run it from a terminal, output still appears.
- `dotnet run`/`dotnet build` (what we did in this session) produce a normal **managed** debug build (a `.dll` run through `dotnet`/an apphost); AOT only applies at `dotnet publish`.
- **AOT toolchain note (README):** the AOT linker doesn't recognise Visual Studio 2026 (v18) yet, so publish from a VS developer environment with `-p:IlcUseEnvironmentalTools=true`.

### 18.5 The Settings app is different

WPF can't be AOT-compiled, so the release publishes it **self-contained** (`--self-contained true -r win-x64`): it carries its own .NET runtime, so users don't need to install anything. Result: a small AOT host + a larger self-contained settings app, side by side in one folder.

### 18.6 Local build commands

```powershell
dotnet build MoonLeap.slnx                       # builds everything (Settings exe must exist for the tray to open it)
dotnet test tests/MoonLeap.Core.Tests            # unit tests
dotnet run --project src/MoonLeap.TrayHost       # run the assistant
```

A running `MoonLeap.TrayHost.exe` **locks its own exe**, so rebuilding while it runs fails; build to another folder (`-p:OutDir=artifacts/check/`) or stop it first.

---

## 19. Tests

`tests/MoonLeap.Core.Tests` — **xUnit**, **1972 tests, all passing** (verified 2026-12-17, plus 62 in `tests/MoonLeap.Brain.Tests`; 759 before Phase 1 added 122 `SafetyGateTests`, then Phase 2 added 35 `CompanionTests` and 2 settings tests, and Phase 3 added 272: `HoldKeyMachineTests`, `DictationFormatterTests`, `PhrasingVariantsTests` and more; the Phase 3 fixes and Phase 4 brought it to 1601 with `BrainRouterTests`, `CommandRewriterTests`, `BrainCatalogTests` and `TokenLedgerTests`). They need no microphone, speech model or Windows UI because they test `MoonLeap.Core` only.

| Test file(s) | What they protect |
| --- | --- |
| `HotkeyChordMachineTests` | The Ctrl+Win state machine (start/abort/restart rules). |
| `PushToTalkRecorderTests`, `AudioFramingTests`, `AudioGainTests`, `SpeechEndpointTests`, `CloudAudioPrepTests`, `CloudSpeechTests` | Recording behaviour, padding/splitting, gain, speech detection, cloud prep and API. |
| `IntentParserTests` (408 lines), `CommandInterpreterTests`, `CommandSearchTests`, `ResolverRegressionTests`, `ContactRecognitionTests`, `ShortTalkTests` | Parsing and resolution. |
| `SoundMatcherTests`, `AdaptationTests` | Phonetic matching, usage/alias learning. |
| `SafetyTests`, `CloseResolutionTests` | Safety rules (never kill shared processes, etc.). |
| `SafetyGateTests` (122 cases) | Every `SafetyGate` rule (§16): fail closed, password fields, protected processes, keys, risky click labels. |
| `WindowAndDesktopTests` (592 lines) | Window/desktop command parsing. |
| `NotchDirectorTests`, `NotchPolicyTests` | What the notch shows when. |
| `SettingsTests`, `ModelLocationsTests`, `HotwordBuilderTests`, `VcfParserTests` | Settings clamping, model discovery, etc. |
| `UtteranceAccuracyTests`, `JsonlBaselineTests` | **Accuracy gates** (below). |

**Accuracy tests:** `Data/utterances.tsv` holds real recogniser output ("heard text" + expected command). `UtteranceAccuracyTests` runs each row through the parser/interpreter and **fails if fewer than 112 of 132 resolve or any wrong action would run**. `JsonlBaselineTests` runs the large synthetic dataset `data/commands/utterances.jsonl`. This is how the author guards against regressions when tuning matching.

---

## 20. Tools, datasets and scripts

| Tool | Purpose |
| --- | --- |
| `tools/MoonLeap.Eval` (443 lines) | CLI to compare speech models on recordings. Modes: `--bench` (decode one recording several ways with timing/memory), `--mem` (memory at load/after decode/after unload), `--live` (use the app's real recognizer on a wav or a folder), `--variants`, `--groq` (measure cloud prep treatments). Env vars: `MOONLEAP_EVAL_HOTWORDS`, `MOONLEAP_EVAL_SCORE`, `MOONLEAP_EVAL_NOBOOST`, `MOONLEAP_JSONL`. |
| `tools/MoonLeap.UiPreview` | `MoonLeap.UiPreview <outDir> [scale]` renders every notch state to PNG. |
| `tools/generate_command_dataset.py` | Generates `data/commands/utterances.jsonl` (≈3,260 lines: `{id, split, text, intent, slots}`) from real intents; reads setting names/aliases from `SystemSettings.cs` so they can't drift. |
| `tools/label_corpus.py` | Interactive tool to hand-label real voice recordings (from `%LOCALAPPDATA%\MoonLeap\corpus`) into `data/commands/corpus_labeled.jsonl`, a *test set that must never be trained on*. It shows the regex parse as a suggestion but never saves it as the label without your explicit `y`, and reports how often you accept suggestions (so the test isn't just a copy of the regex). |

Debug environment variables (PowerShell: `$env:NAME="1"`): `MOONLEAP_DEBUG_WAV=1` (save last utterance to `%TEMP%\moonleap-last.wav`; `=corpus` keeps all), `MOONLEAP_HOTWORDS=1`, `MOONLEAP_BOOST=1`, `MOONLEAP_CLOUD_PREP=Raw|Padded|Light|Standard`.

Typed test modes (act on your real PC!): `MoonLeap.TrayHost --say "close notepad" [--dry]`, `--list-running`, `--explorer`.

---

## 21. Installer, CI and release pipeline

### 21.1 `installer/build.ps1`

1. `dotnet publish` the tray host: Release, `win-x64`, **AOT**, `MoonLeapGuiHost=true`, into `artifacts/package`.
2. `dotnet publish` the settings app: **self-contained**, same folder.
3. Verify both exes exist; copy README, `docs/models.md`, `EULA.txt` in.
4. Find Inno Setup's `ISCC.exe` (install via Chocolatey if missing) and compile `installer/MoonLeap.iss` → `artifacts/MoonLeap-<version>-setup.exe`.

### 21.2 `installer/MoonLeap.iss` (Inno Setup)

Per-user install (`PrivilegesRequired=lowest`) into `{localappdata}\Programs\MoonLeap` (no admin rights needed); shows the EULA; Start-menu (and optional desktop) shortcuts; an optional task writes `HKCU\...\Run\MoonLeap` so it **starts at sign-in** (and the uninstall removes it); a `[Code]` section ends running MoonLeap processes with `taskkill /F /T` before an upgrade/uninstall (the host has no window for Windows' Restart Manager to ask; both programs keep state on disk as it changes, so nothing is lost), and the uninstaller asks whether to keep your settings and speech models. At the end of setup two optional checkboxes appear: *Open MoonLeap Settings* (only offered when no speech model is installed yet, via `Check: not HasSpeechModel`) and *Start MoonLeap now*.

### 21.3 GitHub Actions (`.github/workflows`)

| Workflow | Trigger | What it does |
| --- | --- | --- |
| `ci.yml` | PRs + pushes to `main` | A **plan** job (Ubuntu) skips code jobs for doc-only PRs; otherwise on `windows-latest`: restore → build (Release, warnings are errors) → run tests (with hang detection) → **AOT publish/installer build** (so packaging breaks on PRs, not at release). A final "CI result" job is what branch protection should require. |
| `codeql.yml` | PRs, `main`, weekly | C# security analysis (results kept as a SARIF artifact while the repo is private). |
| `release.yml` | Tag `vX.Y.Z` | Test → run `installer/build.ps1` → zip the package → write `SHA256SUMS.txt` → (optional) build-provenance attestation (public repos only) → attach everything to a GitHub Release. |
| `dependabot.yml` | weekly | Updates the pinned Action SHAs. |

Security hygiene: every Action is pinned to a **full commit SHA** (with the version in a comment); workflows start with `permissions: {}` and each job states its own.

To release: push a tag like `v0.1.0`; the workflow does the rest.

---

## 22. History: from the first commit to now

**Before git.** `docs/FINDINGS.md` says the project started in a folder on the author's PC that was *not a git repo*, working from WSL with `dotnet.exe`. It began as a research brief (`REQUIREMENTS.md`): a hold-to-talk voice assistant, ~99% accuracy target, hotkey→indicator under 100 ms, speech-end→action under 500 ms, ~0% idle CPU. The research chose **C# + .NET 10 Native AOT** (matches TidyWindow and gives easy Win32 access) and **sherpa-onnx + Parakeet**. The name "MoonLeap" was picked by the user after several rounds.

**Capabilities were built roughly in this order** (reconstructed from FINDINGS and CHANGELOG):
1. Hotkey hook + chord machine; mic capture; first streaming zipformer model (poor: garbled, repeated partials) → switched to **offline Parakeet**.
2. The rules NLU (normalizer → intent parser → command parser → matcher → interpreter) and app open/close.
3. Hard parts of **closing** (process maps, Store apps, Explorer, tray apps, force-kill ladder), voice confirmation.
4. Speech accuracy + RAM study (padding, long-audio splitting, model comparison, working-set trimming).
5. Settings app (WPF), notch window + tray icon, in-app model install.
6. Window control, virtual desktops, files & folders, WhatsApp calls/typing.
7. Cloud (Groq) speech option, Silero VAD prep.
8. Installer, CI, CodeQL, release workflow, single-instance behaviour.

**Git history (17 commits, 2026-11-15 → 2026-12-16).** The repository on GitHub starts with the first commit `8dd30db` ("Add unit tests for SoundMatcher, Utterance accuracy, and VCF parser; implement evaluation tools") which already contains **124 files / ~11.8k lines** — the earlier private work was imported at once. Then:

| Date | Commit (shortened) | What changed |
| --- | --- | --- |
| 11-15 | `6efae53`, `932ba1f` | In-app speech model management (install/uninstall with progress, model catalog/locations, tests, docs). |
| 11-16 | Refactor themes and UI components | Settings look. |
| 11-16 | Push-to-Talk with audio recording and speech detection | Recorder improvements. |
| 11-16 | App management: launch/close/force-kill, `AppProcesses` | Process handling. |
| 11-16 | `label_corpus.py` (+ big NLU work, `utterances.jsonl`, window-state & virtual-desktop code) | Dataset + labelling tool + window/desktop control. |
| 11-16 | `441d442` UI polish | Detail labels and phrase lists. |
| 11-16 | `0bcab99` Files + WhatsApp integration | `WhatsAppBridge.Call` etc. |
| 11-16 | `bcf459d` File management & shell integration | `FileCommands`, `ExplorerShell`, `IntentParser.Files`. |
| 11-16 | `d12f1d4` CodeQL SARIF handling | CI. |
| 11-16 | `25749c9` Inno Setup installer | `installer/`, `ParentConsole`, GUI host switch. |
| 11-16 | `c399a81` Fix tray host project file | An XML comment can't contain `--` (it broke the build). |
| 11-16 | `cd1fe8d` Speech recognition engine + cloud | Groq, Silero, `EngineRecognizer`, `CloudKeyStore`. |
| 11-16 | `bf56af7` Merge | Merge of `main`. |
| 11-16 | `37525d1` | App launching/tracking: better process attribution and window management. |
| 12-16 | `f781b01` | **Renamed Daxon → MoonLeap** (solution, projects, namespaces, installer, docs, datasets). The spoken prefix now accepts "moon" / "moonleap" / "moon leap". Fixed doubled UTF-8 BOMs that broke csproj loading. |
| 12-16 | (uncommitted) | **Phase 0 of the agent plan:** `Program.cs` split into the `MoonLeapHost` partial class (§3.4) with no change in behaviour; `THIRD_PARTY_NOTICES.md` added; the agent-mode safety rule written into FINDINGS §5. |
| 12-16 | (uncommitted) | **Fixes from your first Phase 0 test:** "open Notepad then force close Notepad" said "Not found" because it was read as one app name: added `CommandSequence` (§9.4). New voice command "open MoonLeap settings". WhatsApp Web mode (§10.6) and the phrasing "send hi to Rahul on WhatsApp". "Open MoonLeap settings" also accepts the usual mishearings ("Moonlight", "moon lip", "moon leaf"). 759 tests. |
| 12-16 | (uncommitted) | **Fix:** the rename had left installed speech models, settings and learned data in the old `Daxon` folders, so MoonLeap said "No speech model". Added the one-time `LegacyDataMigration` (§17). |
| 12-17 | (uncommitted) | **Phase 1 of the agent plan:** `SafetyGate` in Core (§16), wired into the tray host through `Host.Safety.cs` for force close, end background, close as administrator and WhatsApp send/call; denied app commands are refused before anything starts. "Force close file explorer" is now refused up front. 881 tests. |

| 12-17 | (uncommitted) | **Phase 2 of the agent plan:** the Moon companion (§11.1): `CompanionMotion`/`CompanionDirector` in Core, `CompanionWindow`/`CompanionRenderer` in Platform.Windows, `CompanionTee` in the tray host, a Settings → Companion page, `--companion-demo`, and `UiPreview --companion`. New crescent icon for the tray, the apps and the installer (§11.2). 918 tests. |

| 12-17 | (uncommitted) | **Phase 4 of the agent plan:** brains (§9.6): any OpenAI-compatible server or Claude, the Auto / Local / Cloud router, DPAPI keys per provider, a Settings → Brains page, `--ask`, and the understand fallback that rewrites Hinglish and slang into known commands. 1601 + 62 tests. |
| 12-17 | e174b96, 75bebc8 | **Phase 3 of the agent plan:** dictate anywhere (§10.8): hold Right Alt or say "type …"; `HoldKeyMachine`, `DictationFormatter` (spoken punctuation, fillers, snippets, custom words, Default/Chill style per app) in Core; `DictationTyper` in Platform.Windows (one character at a time, re-checking the window and field, never a password box); a Settings → Dictation page. Local understanding upgrade (§9.5): many more WhatsApp phrasings, music keys, "play X on Spotify/YouTube", "open X and do Y". 1190 tests. |

Current state: **Unreleased** in the CHANGELOG (no tagged release yet), 1190 passing tests. Next: the agent plan in §28.

---

## 23. Bugs and lessons learned

From `docs/FINDINGS.md` §6 and §10 — each one teaches a design rule.

| Symptom | Root cause | Fix |
| --- | --- | --- |
| "Close X" much worse than "Open X" | Open chooses among hundreds of apps with clean names; Close hears the verb glued to the name ("close water") and the candidate list was polluted. | Usage prior, close-specific thresholds, process-map cleanup, voice confirm. |
| `git`, `node`, `icacls` learned as "Cursor" | `AppTracker` recorded every process spawned in its watch window. | Record only seed processes; `SharedProcesses` denylist. |
| "Close cursor" closed it twice | Two entries with the same name | `MergeSameName` |
| "close it" saved as a nickname | Auto-learn accepted anything | `AliasPolicy.IsLearnable`, learn on 2nd confirmation |
| "Open what app" opened Firewall | "what"/"with" share skeleton "vt" | Short skeletons discounted ×0.6 |
| "Microsoft Store" ≈ "Microsoft Edge" | Shared token | Token-coverage weighting |
| Microsoft Store couldn't be closed | Window owned by `ApplicationFrameHost` | `StoreWindows` frame detection |
| WhatsApp "not running" | Process is `WhatsApp.Root` | Link by Store package folder |
| Gemini "not running" (tray app, no window) | No window | Name-prefix link + background processes |
| Start menu popped on release | Nothing suppressed it | Inject `0xE8` tap |
| Last word dropped ("Open" for "Open Chrome") | No silence around push-to-talk audio | `AudioFraming.Pad` (250 ms / 400 ms) |
| ~1 GB RAM | 700 MB weights + ONNX scratch that grows with clip length | Decode long audio in pieces; working-set trim |
| Hotwords made things worse | Boosted "Claude" stole the verb "Close" | Skip names that sound like command words; off by default |
| Slowing audio / denoisers | Tried; made real recordings worse | Rejected, not built |
| Memory-mapping weights | ONNX Runtime copies them anyway | Rejected |
| Pasted logs "still broken" | User ran an older build | Check build time before debugging |

Build-time gotchas: CsWin32 namespace clashes; NAudio `WaveInEvent` obsolete → `WaveIn`; console live-preview spam when a long partial line wrapped (truncate, print on change); `.gitignore` had `models/` which also ignored `Models/` source folders on case-insensitive Windows → changed to `/models/`; an XML comment can't contain `--`.

Meta-lesson recorded in FINDINGS: *analyse the root cause rather than patching*; the author prefers a recommendation over a survey of options.

---

## 24. Known limitations and open work

- Misheard **command verb** ("Raws File Explorer") may still be "not understood"; remaining failures are mostly the recogniser not hearing the target.
- **RAM while in use ≈ 700 MB** with a 0.6B model (190 MB with 110M, which needs a close mic).
- No resumable model downloads; the host doesn't notice an uninstall of the model it has loaded until the next load.
- Not built: **TidyWindow plugin contract**, TTS replies, an always-on wake word, non-English commands, and everything in the agent plan (§28).
- No speech model ships with the app: on a fresh PC, Ctrl+Win shows "No speech model" until you install one in Settings → Speech.
- Some voice flows were not yet verified live (voice yes/no, multi-process close of big game launchers, WhatsApp keystroke search with a real contact) per FINDINGS §7 (written 2026-11-15; later work has since added more).
- **WhatsApp Web:** element names are WhatsApp's English ones (another language finds no search box and types nothing); MoonLeap opens the top search result, and the question names the chat that opened, and calls need the desktop app.
- **WhatsApp desktop calls via the header button** (`WhatsAppBridge.Call.cs`) use the CsWin32 COM interfaces, which throw "Built-in COM has been disabled" in this host; they fall back to the ms-voip-call link. Moving them to `RawUia` is part of plan phase 5.
- Virtual-desktop control needs Windows 11 22H2+.
- License is undecided; builds are unsigned (SmartScreen will warn).

---

## 25. How to run, build, test and debug yourself

You already did the first part in this session:

```powershell
cd D:\MoonLeap
dotnet build MoonLeap.slnx
dotnet run --project src/MoonLeap.TrayHost
```

Then:

1. A tray icon appears and the notch says "MoonLeap is ready".
2. Click the tray icon → **Settings** window opens (that's `MoonLeap.Settings.exe`, §12).
3. **Settings → Speech → Install** a model (110M is the smallest: ~103 MB download).
4. Hold **Ctrl+Win**, say "open notepad", release.

Try without speaking (careful: it acts on real windows):

```powershell
dotnet run --project src/MoonLeap.TrayHost -- --say "open notepad" --dry   # show what would happen
dotnet run --project src/MoonLeap.TrayHost -- --say "open notepad"
dotnet run --project src/MoonLeap.TrayHost -- --list-running
```

Run tests: `dotnet test tests/MoonLeap.Core.Tests`.

Render screenshots of all settings pages: `src\MoonLeap.Settings\bin\Debug\net10.0-windows\MoonLeap.Settings.exe --screenshots C:\temp\shots`.

Where to look when something is wrong: the console output of the tray host (`> "text"`, `-> Execute…`, timing), `MOONLEAP_DEBUG_WAV=1`, and `%APPDATA%\MoonLeap\settings.json`.

**Before you start a dev build:** quit any installed MoonLeap from its tray icon (right-click → Quit). Only one MoonLeap can run at a time (§5, the single-instance mutex), so while the installed copy is running, `dotnet run` just opens Settings and exits. A running host also locks its own `.exe`, so stop it before rebuilding.

### 25.1 The "nothing changed" check after a refactor

Use this whenever code is moved around without meant behaviour changes (Phase 0 used it):

1. **Before** the change, run the same typed commands with `--dry` and save the output:
   ```powershell
   dotnet build MoonLeap.slnx
   $exe = "src\MoonLeap.TrayHost\bin\Debug\net10.0-windows\MoonLeap.TrayHost.exe"
   "open notepad","close chrome","force close notepad","go to desktop 2","open downloads" |
     ForEach-Object -Begin { $i = 0 } -Process { $i++; & $exe --say $_ --dry | Select-String -NotMatch "apps from cache" | Out-File "before\$i.txt" }
   ```
2. **After** the change, run it again into an `after\` folder and compare: `Compare-Object (Get-Content before\1.txt) (Get-Content after\1.txt)` (no output means identical).
3. `dotnet test tests/MoonLeap.Core.Tests` must still pass every test (1190 today).
4. `--dry` stops before questions and before anything really happens, so finish with a **live** check: Ctrl+Win "open notepad", "close notepad", "force close notepad" (answer once by voice and once with **Y**), a misheard name that triggers "Did you mean…?", a WhatsApp message (the question stays open), and the tray's Pause and Quit.

---

## 26. Suggested reading order for the code

1. `README.md` → `docs/architecture.md` (the map).
2. `src/MoonLeap.Core/Input/HotkeyChord.cs` (small, self-contained, with tests).
3. `src/MoonLeap.Platform.Windows/Input/LowLevelHotkeyHook.cs` (how Windows hooks work).
4. `src/MoonLeap.Core/Audio/PushToTalkRecorder.cs` and `AudioFraming.cs`.
5. `src/MoonLeap.Speech/ParakeetRecognizer.cs`.
6. `src/MoonLeap.Core/Nlu/TextNormalizer.cs` → `IntentParser.cs` → `CommandParser.cs` → `AppMatcher.cs` → `CommandInterpreter.cs` (the "brain").
7. `src/MoonLeap.TrayHost/Host.cs` and its parts: read `HearAsync` (Host.Hear.cs), `HandleAsync` (Host.Route.cs), `ExecuteAsync` (Host.Apps.cs), `AskAsync` (Host.Ask.cs), and `OnChordSignal` (Host.cs).
8. `src/MoonLeap.Platform.Windows/Apps/WindowCloser.cs`, `RunningApps.cs`, `AppLauncher.cs`.
9. `src/MoonLeap.Platform.Windows/Ui/NotchWindow.cs`.
10. `src/MoonLeap.Platform.Windows/Settings/SettingsApp.cs` and `SettingsStore.cs`, then `src/MoonLeap.Settings/App.xaml.cs`, `MainWindow.xaml`, `ViewModels/SettingsViewModel.cs`.
11. `docs/FINDINGS.md` — read it last as the story of *why* the code looks the way it does.
12. `tests/MoonLeap.Core.Tests/IntentParserTests.cs` — the best "specification" of what commands mean.

---

## 27. Glossary

| Term | Meaning |
| --- | --- |
| **AOT / Native AOT** | Ahead-of-time compilation of .NET to a native exe. Small, fast start, no runtime needed; forbids reflection-heavy code. |
| **CsWin32** | Source generator that creates Win32 P/Invoke bindings from a list of names. |
| **P/Invoke** | Calling native (Win32) functions from C#. |
| **Low-level keyboard hook** | `WH_KEYBOARD_LL`: Windows calls your callback for every key event system-wide. |
| **Chord** | A combination of keys held together (here Ctrl+Win). |
| **sherpa-onnx** | Library that runs speech models through ONNX Runtime. |
| **Parakeet** | NVIDIA's family of speech recognition models. |
| **Transducer / `nemo_transducer`** | The model architecture type (encoder + decoder + joiner). |
| **int8** | 8-bit quantised weights: smaller/faster than float. |
| **VAD** | Voice activity detection (finding where speech is). Silero is the VAD model used. |
| **Hotword** | A word the decoder is nudged to prefer. |
| **WER** | Word error rate, the standard speech-accuracy metric. |
| **NLU** | Natural-language understanding — here: rules, not a language model. |
| **Jaro-Winkler / edit distance** | String-similarity measures used for fuzzy app-name matching. |
| **Consonant skeleton** | A word reduced to its consonants, so mishearings that keep consonants still match. |
| **CMU dictionary** | Public word→pronunciation dictionary, embedded gzip'd in Core. |
| **WM_CLOSE** | Window message asking a window to close politely (the app can show "save?"). |
| **ApplicationFrameHost** | The process that owns the windows of UWP/Store apps. |
| **DPAPI** | Windows' per-user data-protection API, used to encrypt the cloud key. |
| **WPF / XAML / MVVM** | Windows UI framework / its markup language / the pattern of binding views to view-model objects. |
| **Mutex (named)** | A system-wide lock used here to detect "already running". |
| **Channel** | .NET's thread-safe producer/consumer queue (`System.Threading.Channels`). |
| **TCS (`TaskCompletionSource`)** | A task you complete manually — used to await a yes/no answer. |
| **Layered window** | A window whose pixels (with alpha) you supply yourself — how the notch is drawn. |
| **Inno Setup** | The tool that builds the Windows installer from `MoonLeap.iss`. |
| **SARIF** | A standard format for static-analysis results (CodeQL output). |
| **TidyWindow** | The author's other project; MoonLeap was planned to become its voice layer (not built). |

---

## 28. Where MoonLeap is going: the agent plan

Decided on 2026-12-16 (the full plan is in `Moonleap_build.md`; the reasoning is in the "Moonleap teardown and battle plan"). The idea in one line: **"the Skydive for Windows: zero tokens when it can, agentic when it must. Any model, your keys, local first."**

- **Reflex** = what MoonLeap already is: the rules NLU (§9). It's instant, offline and costs 0 tokens, and it stays allowlist-only.
- **Cortex** = a new AI "brain" for anything the reflex layer doesn't understand. It reads the screen as text (Windows UI Automation, or the browser DOM), not pixels, and writes one short command per line (`click #12`, `type #4 "hi"`, `press ctrl+s`). MoonLeap carries each line out as soon as it arrives, through one `SafetyGate` (FINDINGS §5).
- **Brains** you can choose from: a built-in local model (Gemma via llama-server), Ollama / LM Studio, or your own key for Groq, OpenAI, OpenRouter, Gemini or Anthropic. The modes are Auto (recommended), Local only and Cloud only. Signing in with a Claude subscription isn't allowed by Anthropic, so Claude works through an API key.
- **Skills**: a task the brain solved once is saved as a replayable macro, so the next time it runs in under a second, offline, at 0 tokens.
- **The Moon companion**: a crescent-moon cursor that flies to whatever MoonLeap is pointing at or clicking.

| Phase | What it adds | Status |
| --- | --- | --- |
| P0 | `Program.cs` split into `MoonLeapHost` (§3.4), behaviour unchanged | Done (pushed on branch phase-0-host-split) |
| P1 | `SafetyGate` in Core | Built and tested (live checks in §16) |
| P2 | Moon companion cursor and new icon (§11.1, §11.2) | Built and tested (`--companion-demo`) |
| P3 | Dictate anywhere: hold Right Alt, or say "type …" (§10.8), plus the local understanding upgrade (§9.5) | Built and tested |
| P4 | Brains page, providers and the Auto router (`--ask`), and the understand fallback (§9.6) | Built and tested (built-in local brain not yet) |
| P5 | Reading the screen through UI Automation (`--uia-dump`): `UiaSnapshotReader`, `TreePruner`/`TreeText`/`TreeDiff`; 50–140 ms per window | Built and tested |
| P6 | Instant commands ("new tab", "erase it", "scroll down", "again"), `CommandGrammar`, `WindowsScreenActor` (`--act`) | Built and tested |
| P7 | Agent mode (`AgentLoop`, `AgentPrompt`, `--agent`), guide mode ("where is …"), Esc twice stops; plus "Hey Moon" wake word (sherpa-onnx KWS) | Built; small local models are weak at multi-step tasks |
| P8 | Browser DOM bridge: Chrome/Edge extension (`--dom-dump`) | Planned |
| P9 | Skills: teach once, reflex forever | Planned |
| P10 | Home, Activity and Insights pages | Planned |
| P11 | Launch kit (README, GEO site, signing), once ownership and license are settled | Planned |

**How each phase works:** build it; then `dotnet build MoonLeap.slnx` must show 0 warnings, every test must pass, and the phase's smoke command must run; this file and FINDINGS get updated; then you get a short "what you'll see / how to try it" list. The next phase starts only after you confirm the current one works. The ideas borrowed from Freefall, OpenJarvis and Clicky are credited in `THIRD_PARTY_NOTICES.md`.

The owner's full Skydive + Freefall feature list is in `docs/reference/skydive-and-freefall-features.md`; its Part 4 maps each feature to the phases above.

---

*End of LEARN_MOONLEAP.md. If something here disagrees with the code, trust the code and the newest commit — and consider updating this file.*
