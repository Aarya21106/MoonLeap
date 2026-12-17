# MoonLeap: findings, decisions and lessons

Read this first if you are a new session (human or AI). It records what was built, why, what broke, and what is still open. Last updated 2026-11-15.

## 1. What MoonLeap is

A standalone, fast Windows voice assistant. Hold **Ctrl+Win**, speak, release; the action runs. It will later plug into the user's TidyWindow project (`../My-projects/TidyWindow`, C#/.NET 10 WinUI 3) to run updates, cleanup and setup scripts. The base comes first.

Base capabilities: open/launch/close/quit/force-close apps, search in Chrome, WhatsApp (open chat, pre-fill a message, search).

Goals from the user: speech understanding about as good as ChatGPT/Claude voice (~99% on commands), very fast, optimized for Windows, a niche name that can rank on Google. The name **MoonLeap** was chosen by the user after several rounds (they rejected generic and hard-to-say names; they wanted a short, Siri-like word).

Dev location: `C:\Users\user\Documents\Developer\MoonLeap` (WSL: `/mnt/c/Users/user/Documents/Developer/MoonLeap`). Not a git repo.

## 2. Stack and build

- C# / .NET 10 (SDK 10.0.403, `global.json` pins 10.0.300), Native AOT, `Microsoft.Windows.CsWin32`.
- Run builds from WSL with `dotnet.exe`. Run tests: `dotnet.exe test tests/MoonLeap.Core.Tests` (99 pass).
- **AOT publish** needs `-p:IlcUseEnvironmentalTools=true` run after `vcvars64.bat`. The linker is not auto-found for Visual Studio 2026 (v18). Result is ~3.5 MB.
- A running `MoonLeap.TrayHost.exe` locks the exe. Build to another dir with `-p:OutDir=artifacts/check/` for tests.
- Typed test modes (no mic needed, they act on the real PC): `MoonLeap.TrayHost --say "close notepad" [--dry]`, `--list-running`.
- Env vars (PowerShell syntax `$env:NAME="1"`, a bare `NAME=1` does nothing): `MOONLEAP_DEBUG_WAV=1` saves the last utterance to `%TEMP%\moonleap-last.wav`; `MOONLEAP_HOTWORDS=1` enables hotword biasing.
- Your tests that touch the live PC (open/close apps) affect the user's real windows. Say so when you close something of theirs.

## 3. Project layout

| Path | Purpose |
|---|---|
| `src/MoonLeap.Core` | Pure logic, no Windows APIs, fully unit-tested: hotkey chord machine, NLU (normalizer, parsers, matcher, interpreter), usage prior, alias policy, shared-process denylist, process tree. |
| `src/MoonLeap.Platform.Windows` | Win32/CsWin32: keyboard hook, mic capture, app catalog/indexing/launching, running-app discovery, window closing/focusing, Chrome, WhatsApp, stores for learned data. |
| `src/MoonLeap.Speech` | sherpa-onnx Parakeet recognizer, hotword builder. |
| `src/MoonLeap.TrayHost` | The executable. `Program.cs` handles the command-line modes and the single-instance check, then runs `MoonLeapHost`, split by stage (since 2026-12-16): `Host.cs` (shared state, start-up, hotkey loop), `Host.Hear.cs`, `Host.Route.cs`, `Host.Apps.cs`, `Host.Desktops.cs`, `Host.Files.cs`, `Host.WhatsApp.cs`, `Host.Ask.cs`. |
| `tools/MoonLeap.Eval` | Compare model directories on a wav file. |
| `tests/MoonLeap.Core.Tests` | xUnit tests. |
| `models/` | Gitignored speech models (parakeet-unified, parakeet-v2, parakeet-v3, parakeet-110m, zipformer-en). |
| `artifacts/` | Scratch builds and test audio. |
| `REQUIREMENTS.md` | Original requirements brief given to the research agent. |

Runtime data on the user's machine:

- `%LOCALAPPDATA%\MoonLeap\`: `apps-cache.json`, `process-map.json`, `usage.json`, `hotwords.txt`, `bpe.vocab`.
- `%APPDATA%\MoonLeap\`: `learned-aliases.json`, `contacts.json` (`{ "Mom": "+9198..." }`, currently empty).

## 4. Architecture decisions and why

### Hotkey (Ctrl+Win)
- `WH_KEYBOARD_LL` hook on a dedicated STA thread feeding a lock-free Channel; the hook callback must return fast.
- `RegisterHotKey` cannot bind modifier-only chords, so the hook is required.
- At chord start inject a synthetic `0xE8` key tap so Windows does not open the Start menu on release. A third key during the chord aborts it. Keys are never swallowed, so other shortcuts keep working.
- Logic lives in the pure `HotkeyChordMachine` so it is unit-testable. Verified on the user's PC (Start menu stays closed).

### Speech-to-text
- sherpa-onnx 2.0.1 with **Parakeet unified English 0.6B int8** (offline, `models/parakeet-unified`); v2, v3 and the light 110M model are fallbacks/options. Measurements and reasons are in section 10. The first streaming zipformer was poor (garbled, repeated partials) and is kept only for Eval.
- Parakeet is very accurate on free speech, ~100–300 ms for a command, but it does not know brand words ("Claude"). Domain biasing is therefore done in the matcher, not the recognizer.
- Transcription runs after the key is released. Live text while speaking comes from a preview loop that re-decodes the latest 8 s about every 0.7 s.
- RAM: ~700 MB while a 0.6B model is loaded (190 MB for `parakeet-110m`), ~50 MB otherwise. The model loads on the first hotkey press (about 1.3 s, overlapping with speech) and unloads after the idle time in Settings.
- **Hotwords are opt-in and risky.** Plain-word hotwords with `ModelingUnit="bpe"` plus a generated `bpe.vocab` (score = -id) and `modified_beam_search` work, but they strip punctuation and a 600-line list changed real words. Capped at 80 short lines (learned apps, launched apps, contacts). Pre-split `▁` pieces are rejected by sherpa in cjkchar mode.

### NLU pipeline (rules, no LLM)
1. `TextNormalizer`: lowercase; strip possessive `'s`; join spelled letters ("v s code" → "vs code"); strip fillers, politeness and lead-ins ("I want you to").
2. `IntentParser` runs first: web search, WhatsApp message/chat/search. It works on the raw text so message bodies keep their wording.
3. `CommandParser`: verbs Open (open/launch/start/run), Close (close/closed/closing), Quit (quit/exit/stop/shut down/end), ForceClose (kill/force close). Handles self-correction ("no wait", "I mean", "actually").
4. `AppMatcher`: score = Blend(JaroWinkler, edit similarity) on both spelling and a consonant "skeleton" (×0.97). Skeleton shorter than 3 is discounted ×0.6. Multi-token names weigh each token 0.95 proportional to coverage.
5. `CommandInterpreter` decides Execute / Confirm / NotFound / NotUnderstood:

| Verb | Execute at | Lead over runner-up | Confirm at |
|---|---|---|---|
| Open | 0.90 | 0.04 | 0.62 |
| Close | 0.80 | 0.08 | 0.64 |
| Quit | 0.90 | 0.04 | 0.70 |

Close is more lenient than Open because it can only pick from the ~dozen running apps, and WM_CLOSE still lets the app ask to save.

6. `UsagePrior`: small boost for recently/frequently used apps (recency 0.12/0.08/0.04 plus frequency up to 0.06), only on apps already scoring ≥0.5. This is what turns mis-heard "close water" into WhatsApp.

### App context ("know every app on the PC")
- `AppCatalog` caches installed apps to disk (loads in 2–29 ms) and refreshes in the background from `Get-StartApps` plus the registry (App Paths exe names, Uninstall publisher).
- `AppEntry.Aliases` and the `AppAliases` table cover common spoken forms (vs code, edge, terminal, chat gpt, store…). `LearnedAliases` stores nicknames the user confirmed.
- `ProcessMap`: after MoonLeap launches an app, `AppTracker` watches new processes (20 s, 6 s for typed commands) and records which processes belong to it, so closing works when the process name differs from the app name.

### Open flow
- If already running, focus it (restore + `SetForegroundWindow`, with an Alt-tap fallback for the foreground lock).
- Otherwise launch via `explorer shell:AppsFolder\<AppID>` or the exe path.
- Report "opened" only when a window actually appears.

### Close flow (the hard part)
1. `RunningApps.Snapshot` lists running things as app entries. It links processes to installed apps by Store package folder, alias, learned map, or name prefix (so `WhatsApp.Root` becomes "WhatsApp", and a windowless `GeminiAppLauncher` becomes "Gemini"). Same-name entries are merged.
2. `WindowCloser.CloseAsync` posts `WM_CLOSE` to visible windows of the app's processes and their descendants (Toolhelp process tree, e.g. Valorant launcher children). It reports: windows left (may be a save prompt), hung app (suggest force close), admin-blocked (`ERROR_ACCESS_DENIED`), background processes left.
3. Quit also posts WM_CLOSE to hidden windows, then asks to force-end remaining processes.
4. `ForceKill` kills the process tree of named roots, always after confirmation.
5. **Special targets:**
   - Store/UWP apps: window is owned by `ApplicationFrameHost`; found by frame windows (non-cloaked, titled) with ids `uwp:<hwnd>`.
   - File Explorer: `explorer.exe` also hosts the taskbar and desktop, so it is never closed or killed. Explorer is represented by its `CabinetWClass`/`ExploreWClass` windows, id `explorerwin:`.
   - Multi-process apps: group id `procs:a|b|c`.

### Voice confirmation
`ConfirmationParser` treats yes/no up to 4 words; anything longer is a new command. `AskAsync` waits on a TaskCompletionSource, polls keyboard Y/N/Esc, 20 s timeout. Commands are serialized with a `SemaphoreSlim` (`RunCommandAsync`) so a spoken answer is not parsed as a second command.

### WhatsApp
- Messages are only **pre-filled** via `whatsapp://send?phone=<n>&text=<t>`; never auto-sent. There is no official personal-account API and unofficial automation risks bans.
- Search sends keystrokes only if WhatsApp is the foreground window.
- Contact names resolve through `ContactStore` (user must fill `contacts.json`).

## 5. Safety rules (do not weaken)

- `SharedProcesses` denylist (git, node, python, mmc, explorer, powershell, conhost, …) is never attributed to an app, never recorded in the process map, and never killed on an app's behalf.
- ForceKill is only ever after an explicit yes.
- `AliasPolicy`: nicknames cannot be command verbs, pronouns, fillers ("it", "the app"), or exceed 3 words.
- Never close `explorer.exe`.
- Audio stays in memory (except the opt-in debug wav). No cloud calls.

**Agent mode (decided 2026-12-16, applies once it is built).** Agent mode can't be allowlist-only, because acting on any app on screen is the point. So the rule changes in a narrow way, not by erosion:
- The reflex layer (everything above) **stays allowlist-only, unchanged**.
- Every action that doesn't come from the reflex layer (agent, browser DOM, skills, MCP, phone remote) passes **one `SafetyGate` in Core**, which answers Allow / Confirm / Deny.
- **Deny:** typing into or reading password fields; killing a `SharedProcesses` process or `explorer.exe`; deleting files; system shortcuts while working in the background.
- **Confirm:** send, submit, pay or buy, delete, credentials, elevated apps, Shift+Delete.
- New users start in dry-run. Esc twice stops the agent, and touching the mouse pauses it. Every run has a step cap and a token cap. A malformed or incomplete action (blank target, unknown kind) is refused (fail closed); a risky one is asked, never silently allowed.
- **Implemented (Phase 1, 2026-12-17)** as the pure class `src/MoonLeap.Core/Safety/SafetyGate.cs` (`SafetyGate.Evaluate(ActionRecord) -> GateVerdict`, 122 tests in `SafetyGateTests.cs`). A blank target or unknown action kind is Deny. **Deny:** anything on a password field; `DeleteFile`; force close / end background of Windows processes (explorer, dwm, csrss, winlogon, lsass, svchost, …, MoonLeap itself), File Explorer windows and `SharedProcesses`; close/quit of protected Windows processes; system shortcuts and Shift+Delete in Background mode. **Confirm:** other force closes and end-background; close as administrator; send message; place call; system shortcuts and Shift+Delete in Drive mode; agent clicks on risky labels (send, pay, buy, delete, submit, sign in, install, allow, call…, whole words only); close/quit and create file/folder when not from the reflex layer. Reflex close/quit stays Allow. The tray host routes force close, end background, close as administrator and WhatsApp send/call through it (`Host.Safety.cs`).

## 6. Lessons learned (bugs and root causes)

- **Renaming the product renames its data folders (2026-12-16).** After Daxon → MoonLeap, the installed speech model, settings and learned data stayed in `%APPDATA%\Daxon` and `%LOCALAPPDATA%\Daxon`, so MoonLeap reported "No speech model". Fix: the one-time `LegacyDataMigration.MigrateFromDaxon()`, run at host and Settings start-up. Lesson: any rename that touches paths needs a migration in the same change.

| Symptom | Root cause | Fix |
|---|---|---|
| Close commands "so problematic" while open worked | Open picks from hundreds of apps with clean app-name audio; Close hears the verb "close" which the model glues to the name ("close water", "Cosette"), and the candidate list was polluted. Several separate bugs stacked. | Usage prior, close-specific thresholds, process-map cleanup, merge, voice confirm (below). |
| Learned `git`, `node`, `icacls` as Cursor and `mmc` as Firewall | `AppTracker` recorded every process spawned in the watch window | Record seed processes only; `SharedProcesses` denylist in `ProcessMap` and `WindowCloser`. A by-name force kill could have ended every `node`. |
| "Close cursor" closed Cursor twice | Two entries with the same name | `MergeSameName` |
| "close it" saved as a nickname for Cursor | Auto-learn accepted any phrase | `AliasPolicy.IsLearnable` |
| "Open what app" launched Windows Firewall | "what" and "with" share skeleton "vt" | Skeletons shorter than 3 discounted ×0.6 |
| "Microsoft store" matched "Microsoft Edge" | Shared token | Token-coverage weighting |
| "clome" → VS Code | Jaro-Winkler alone is too loose | Blend with edit similarity; raised thresholds |
| Microsoft Store could not be closed | Window owned by ApplicationFrameHost | `StoreWindows` frame detection; post-close check ignores cloaked windows |
| File Explorer "not running" | explorer.exe was excluded from `RunningApps` | `ExplorerWindows` (CabinetWClass) |
| WhatsApp "not running" | Process is `WhatsApp.Root` | Link processes to installed apps by Store package folder |
| Gemini "not running" (tray app) | No window | Name-prefix link of windowless processes + `includeBackground` |
| "Closed X" / "I want you to…" / "Microsoft's" not parsed | Missing verb forms and lead-ins | Added to normalizer/parsers |
| Start menu popped on Ctrl+Win release | No suppression | Inject `0xE8` tap at chord start |
| Pasted logs looked like fixed bugs still broken | The user ran an older build | Tell them to restart MoonLeap; check build time before debugging |

Build-time gotchas:
- CsWin32: `SetWindowsHookEx` returns `HHOOK` (no SafeHandle), so unhook manually; key-message constants are missing, define locally.
- Toolhelp: use `Process32FirstW/NextW` with a `SafeFileHandle` wrapper; ANSI variants and `HANDLE` vs `SafeHandle` mismatch otherwise.
- Inside namespace `MoonLeap.Platform.Windows`, `Windows.Win32` clashes: write `global::Windows.Win32…`.
- NAudio `WaveInEvent` is obsolete; use `WaveIn` (30 ms buffers). Stop must wait for the last buffer.
- Console live-preview: reprinting the whole partial line past terminal width spams lines; truncate and only print on change.

## 7. Verified vs not verified

Verified on the user's PC (by voice or typed): hotkey, Parakeet v2 transcription, open/close Notepad, Microsoft Store, WhatsApp close/quit ladder, File Explorer open/focus/close with explorer.exe surviving, 99 unit tests.

**Not yet verified by voice:** yes/no voice confirmation, usage-prior effect live, live preview, multi-process close of Valorant (descendant closing is only unit-tested), WhatsApp keystroke search, Chrome search execution (dry-run only), WhatsApp message with a real contact.

## 8. Known limitations and open work

- **Misheard command verb** ("Raws File Explorer", "Cloth water") is still NotUnderstood. Idea: fuzzy verb matching when the rest resolves to a running app.
- **RAM while in use is still ~700 MB** with a 0.6B model; only the 110M model lowers that (section 10). There is no launch-time load any more.
- **Settings and system controls**: "open power settings", Wi-Fi, Bluetooth, hotspot, volume are not handled. Plan: `ms-settings:` deep links plus a small command table.
- Possible: `IApplicationActivationManager` for more reliable Store app launch.
- Optional cloud STT fallback was discussed, not built.
- Quit on tray apps (WhatsApp) needs a force-end confirmation by design.
- Console output from the background tracker can interleave with other output.
- **Not built:** tray icon/HUD overlay, autostart, TTS replies, the TidyWindow `IMoonLeapCommand` plugin contract (command name, parameter schema, example phrases, handler; TidyWindow must keep its own preview-before-change safety).

## 9. Working agreements with this user

- They give terse, voice-dictated messages and paste terminal output as feedback. Read the pasted log for the real failure; check whether it came from an old build.
- They want root-cause analysis, not patches ("properly analyze what's the main issue").
- They dislike random or generic suggestions (naming phase); give a recommendation, not a survey.
- Do not start new features (settings pages, RAM work, TidyWindow integration) without their go-ahead.

## 10. Speech accuracy and RAM study (2026-11-15)

Trigger: the user saw ~1 GB of RAM and poor recognition. Measured with `tools/MoonLeap.Eval` on their own recordings (`artifacts/clip.wav`, and a 73 s mumbled command list in `%LOCALAPPDATA%\MoonLeap\corpus`); raw outputs are in `artifacts/bench/`.

Root causes found:

1. **No silence around the audio.** Push-to-talk audio starts and ends on the speech, and the model then drops the last word ("Open" for "Open Chrome", "Random" for "Random stuff"). Fixed: `AudioFraming.Pad` (250 ms before, 400 ms after) on every decode, in `ParakeetRecognizer.Decode`.
2. **Weak mic signal away from the mouth.** The mumbled recording has speech at -37 dBFS, only ~13 dB above the room noise (-50 dBFS); close to the mic it is -22 dBFS and every model is right. This is acoustic; software cannot add signal. The model choice decides how well it copes.
3. **Hotword beam search on unpadded short clips** returned things like "Yeah." and "Google." (v2) or turned "Withering waves" into "Whatsapps." With padding it is about neutral, neither better nor worse than greedy.
4. **The "1 GB"**: ~700 MB of weights plus ONNX Runtime scratch memory that grows with clip length and is kept (2 s: +35 MB, 8 s: +135 MB, 15 s: +270 MB, a 73 s clip far more). Fixed: audio over 10 s is decoded in pieces cut at pauses (`AudioFraming.SplitAtPauses`), which also fixes lost words on long dictation (v2 is unstable past ~69 s in one piece).

Models compared (int8, 4 threads, Ryzen 5 9600X):

| Model | RAM loaded | Load | 2 s decode | Mumbled, far mic | Clear, close mic |
|---|---|---|---|---|---|
| `parakeet-unified` (NVIDIA unified English 0.6B, Apr 2026) | ~700 MB | 1.3 s | ~75 ms | best: every command right | right |
| `parakeet-v2` | ~700 MB | 1.5 s | ~70 ms | good, a few wrong ("venue a tree") | right |
| Parakeet Ultra 0.6B (Moondream, multilingual) | ~700 MB | 1.3 s | ~77 ms | worse than v2 in English | not kept |
| `parakeet-110m` (TDT 110M) | ~190 MB | 0.6 s | ~32 ms | weak ("Open Croos Grove", "Open parcel") | right |
| Parakeet Redux (ternary) int8 | smaller | - | - | not tested: its own card reports 13.9% WER at int8 against 7.6% fp32 | - |

Also tried and rejected: speech denoisers in front of the model (GTCRN, DPDFNet baseline/2/8) made both the small and the large model worse on the noisy recording.

Decisions:

- "Automatic" now prefers `parakeet-unified`, then v2, v3, 110m. Same RAM as before, clearly better on hard audio.
- `parakeet-110m` is the low-memory option in Settings. Use it only with a close mic.
- No model load at launch; it loads on the first hotkey press.
- There is no smaller model that keeps the accuracy. If in-use RAM must drop further, the options are a headset/closer mic plus `parakeet-110m`, or a shorter unload time.

Eval tool modes added: `--bench <wav> <modelDir> [hotwords|-] [denoiser.onnx]` (splits a recording at pauses and decodes each clip several ways, with timing and memory), `--mem <modelDir>` (memory at load, after decodes, after unload), `--live <wav|folder> <modelDir>` (through the app's real recognizer).

### Keeping the loaded model out of physical RAM (2026-11-15)

- **Memory-mapping the weights does not work here.** Re-saving the encoder with its weights in an external file (the form ONNX Runtime can map) still gave 615 MB private memory against 690 MB: the runtime copies the weights. It would need a custom sherpa-onnx/ONNX Runtime build.
- **Working-set trim works.** `WorkingSet.Trim()` (Platform.Windows) runs 3 s after each transcription. Measured with `MoonLeap.Eval --mem`: working set 925 MB to 1 MB; the next 2 s decode takes 103 ms instead of 68 ms, then back to normal. Windows keeps the pages cached while RAM is free and writes them to the page file (SSD) when another app needs the room.
- What it does not change: the commit charge (Task Manager's "Commit size") stays ~700-960 MB until the idle unload, and a decode still needs the whole model in RAM for its ~100 ms. If Windows has actually paged the model out, the next command re-reads it from the page file (not measured; expect roughly the cold-load time).

### Accuracy on the user's own recordings (2026-11-15)

Method: `tests/MoonLeap.Core.Tests/Data/utterances.tsv` holds real recogniser output (heard text, expected command). `UtteranceAccuracyTests` runs each row through `IntentParser` + `CommandInterpreter` and fails if fewer than 112 of 132 resolve (run or "Did you mean" containing the right answer) or any wrong action runs. `MOONLEAP_UTTERANCES=<tsv>` scores another set (for example the output of `MoonLeap.Eval --live` for a model or hotword setting). `MoonLeap.Eval --live` reads `MOONLEAP_EVAL_HOTWORDS="A;B"` and `MOONLEAP_EVAL_SCORE`.

- **Slowing the audio does not help.** sox `tempo` 0.85 and 0.7 fixed very fast synthetic speech but made the user's real clips worse (clearly wrong: 4 at 1.0x, 9 at 0.85x, 7 at 0.7x). Not built.
- **A boosted app name that sounds like a command word steals the verb.** With "Claude" boosted, "Close ..." was heard as "Claude ..." in 15 of 94 clips; with no boosting, 0. `HotwordBuilder` now skips names whose sound is within 0.72 of open/close/quit/exit/start/stop/launch/search. Chrome (0.70) is kept.
- **Settings pages compete with apps** in one sound-ranked list (`SystemSettings.Entries`), so "open displacities" asks about Display Settings instead of failing.
- **A non-verb first word is repaired by what follows it** (`CommandParser.GuessVerbs`): the rest is tried under open/close/quit, the verb that makes the target resolve wins, with a small bonus for sounding like the first word. Only a result that would run without asking is accepted.
- **Vague targets** ("this one", "it") are not looked up (`AliasPolicy.IsVague`): "Open this one" had been opening Discord.
- **Nicknames are learned on the second identical confirmation** (`ConfirmationCounter`, `learned-pending.json`), and apply to settings pages. One fluke "yes" had made "this file" mean Discord.
- **Models on 94 clips** (correct outright / after a question / missed, hotwords on): unified 74/10/7, v2 69/9/12, v3 67/8/15, 110m 60/12/20. The unified model stays the default. Boost strength 0.5 to 1.5 made no difference (default 1.0).
- Remaining failures are mostly the recogniser not hearing the target ("Open plot" for Claude, "Close looted" for Close Bluetooth). With hotwords, "Open this one" was once heard as "Open Discord".

## 11. In-app model install (2026-11-15)

- Models are no longer a manual step: Settings → Speech lists the four catalog models with Install / Uninstall (`MoonLeap.Core/Models`, `MoonLeap.Settings/Models/ModelInstaller.cs`). Archives come from the sherpa-onnx `asr-models` release, hashes pinned from GitHub's asset digests. The `parakeet-unified` and `parakeet-110m` local copies were confirmed identical in file size to `...unified-en-0.6b-int8-non-streaming` and `...parakeet_tdt_transducer_110m-en-36000-int8` (the `tdt_ctc` 110M archive is a different model).
- Installed models go to `%LOCALAPPDATA%\MoonLeap\models` so a release ZIP unpacked anywhere works; the old "models folder above the exe" lookup still works.
- Unpacking uses Windows' own `tar.exe` (reads `.tar.bz2`), so no compression library was added.
- The host resolves the model each time it loads (`ParakeetRecognizer` takes a `Func<string>`), starts with none installed, and on a press with no model shows an error in the notch and opens Settings → Speech once per session.
- Uninstall renames the folder first; Windows refuses that while a file inside is open, so a model MoonLeap has loaded is never half-deleted (tested).
- `.gitignore` had `models/`, which on Windows (case-insensitive) also ignored the new `Models/` source folders; it is now `/models/`.
- Not done: resumable downloads, and the host does not yet notice an uninstall of the model it has loaded until it next loads.
