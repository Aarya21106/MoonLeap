# MoonLeap: base voice assistant for Windows

Status: original requirements brief from the research phase. The base is now built; see `docs/FINDINGS.md` for current state, decisions and lessons.
Later goal: MoonLeap becomes the voice layer for TidyWindow (WinUI 3, C#/.NET 10, `My-projects/TidyWindow`). Build the base standalone first.

## 1. Goal

A tiny, always-ready Windows voice assistant. The user presses a global hotkey, speaks naturally, and the right action happens. It must feel instant and understand speech about as well as ChatGPT/Claude voice mode (target: about 99% correct on the supported command set).

## 2. Scope of v0 (base)

| # | Capability | Example utterances |
|---|---|---|
| 1 | Open an app | "open Spotify", "launch VS Code" |
| 2 | Close an app | "close Chrome", "close all browsers" |
| 3 | Web search in Chrome | "search Chrome for best mechanical keyboard" |
| 4 | WhatsApp: open chat | "open WhatsApp chat with Mom" |
| 5 | WhatsApp: send message | "message Rahul on WhatsApp I'll be late" |
| 6 | WhatsApp: search | "search WhatsApp for invoice" |

Out of scope for v0: TidyWindow integration (cleanup, updates, setup scripts), multi-turn conversation, smart-home or media control, wake word ("hey Moon"), non-English languages, mobile.

## 3. Interaction model

- Global hotkey: **Ctrl+Win** (hold-to-talk by default; evaluate toggle mode too). Ctrl+Win is a modifier-only chord, so `RegisterHotKey` cannot bind it. Research how to capture it reliably (low-level keyboard hook, Raw Input) without the Start menu opening and without breaking other shortcuts.
- Speech ends on release of the hotkey, or on voice-activity end-of-speech in toggle mode.
- Instant feedback: small overlay or tray indicator (listening, thinking, done, error) and an optional short sound. Text of what was heard is shown so the user can see misrecognitions.
- Optional spoken reply (TTS) for confirmations. Off by default.

## 4. Speech understanding (the hard part)

- Streaming speech-to-text with partial results, so processing starts before the user stops talking.
- Accuracy target: at least 99% correct action on a test set of at least 500 recorded commands, covering Indian English accents, background noise, fast speech, and filler words ("um", "uh, open, uh, Chrome").
- Domain biasing: feed the recogniser and the parser the names of installed apps (Start menu, UWP/Store apps, running processes) and the user's WhatsApp contacts, so "Spotify" is not heard as "spot a fly".
- Intent parsing: map the transcript to a structured command (`{action, target, args}`), tolerating paraphrase ("shut down Chrome", "kill Chrome", "get rid of Chrome").
- Self-correction handling: "open Chrome, no wait, Edge" resolves to Edge.
- Unknown or low-confidence input: ask a short clarifying question or show candidates. Never guess on destructive actions.
- Research question: a fully local pipeline (on-device STT plus small model or rules) versus a hybrid with a cloud STT/LLM fallback, judged on accuracy, latency, cost, and privacy.

## 5. Performance targets (hard requirements)

| Metric | Target |
|---|---|
| Hotkey press to listening indicator | under 100 ms |
| End of speech to action started | under 500 ms local (under 1 s with a cloud fallback) |
| Idle CPU | about 0% |
| Idle RAM | as low as possible (aim under 50 MB without the model loaded, with the model lazy-loaded or memory-mapped) |
| Cold start to ready | under 1 s |
| Install size | small, with models downloaded or bundled as an explicit choice |

## 6. Language and runtime (research decision)

The user wants a very fast, very optimized language for Windows. Candidates to compare:

- Rust (windows-rs)
- C# with .NET 10 Native AOT (matches TidyWindow and gives the easiest integration later)
- C++
- Go
- A hybrid: a native core plus a thin shell

Decision criteria: startup time, idle memory, binary size, Win32/UI Automation/COM ergonomics, availability of speech and ML runtimes (ONNX Runtime, whisper.cpp, Windows speech APIs), ease of embedding in or talking to TidyWindow (in-process library, named pipe, or local IPC), and long-term maintainability for one developer.

Develop and run on Windows (native Windows build), not inside WSL, because the assistant controls Windows apps and audio.

## 7. Windows integration needs

- **Audio capture:** low-latency microphone input (WASAPI), device selection, noise suppression, voice-activity detection.
- **App launch:** resolve names to Win32 apps (Start menu shortcuts, App Paths, `where`) and packaged/UWP apps (`shell:AppsFolder`, AUMID). Fuzzy match with aliases ("VS Code" is `Code.exe`).
- **App close:** enumerate processes and windows, send a graceful close (`WM_CLOSE`) first, and only then offer a forced kill. Warn about unsaved work. Support "close all X".
- **Chrome search:** open a search URL in Chrome specifically, even if it is not the default browser; reuse an existing window when possible.
- **WhatsApp:** research the most reliable route: the `whatsapp://send?phone=&text=` URI, the desktop app, WhatsApp Web, or UI Automation. There is no official personal-account API, so avoid unofficial automation that risks account bans. Resolve contact names to numbers; only send after confirmation.
- **Elevation:** work as a normal user. Identify what needs admin rights (for example closing elevated apps).
- **Autostart:** start with Windows quietly, with a tray icon and a pause/quit menu.

## 8. Safety and privacy

- Confirmation before anything outward-facing (sending a message) or destructive (force-closing an app with unsaved data).
- Action allowlist and a clear command registry. The model cannot run arbitrary shell commands.
- Audio is processed in memory and never written to disk by default. Cloud use is opt-in, and the user sees what is sent.
- Local log of actions (what was heard, what ran) with a clear-all option.

## 9. Architecture constraints (for the TidyWindow integration later)

- A reusable core (audio, STT, intent, command registry) separate from the UI shell.
- Commands are plug-ins registered with a name, a parameter schema, example phrases, and a handler. TidyWindow later registers "run all updates", "run cleanup" and "run setup script" the same way.
- A stable IPC or library boundary so TidyWindow can host it or call it. TidyWindow actions must keep its own preview-before-change safety model, so voice never silently bypasses it.

## 10. Deliverables for the research agent

1. A recommended stack (language, STT engine, VAD, intent approach) with a comparison table and the reasons for each pick.
2. Measured or sourced numbers: latency, RAM, accuracy (WER) on accented English, binary size.
3. A reliable approach for the Ctrl+Win hotkey.
4. The best route for WhatsApp messaging, with risks.
5. A proposed architecture diagram and project layout.
6. A phased plan: a prototype in days, then v0, then TidyWindow integration.
7. Risks and open questions.
