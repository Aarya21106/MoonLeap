# Skydive and Freefall: every feature and activity (reference)

Saved 2026-12-17 from the owner's research note, as input for the agent plan (LEARN_MOONLEAP.md §28). Sources: OpenAI's Skydive launch page, the MacStories hands-on review, and Freefall's README. Skydive facts are as of its 14 Dec 2026 launch; anything not on those pages is marked unknown.

## Part 1: OpenAI Skydive

**What it is.** A voice-first computer-use agent in the ChatGPT desktop app for macOS. One model (GPT-6.1 Terra) receives live video and audio of the desktop as a stream and acts at the same time, replacing "screenshot, wait, act". Voice goes in as audio tokens (no separate speech-to-text). Works with any Mac software.

**The "Sky" icon.** A floating blue orb plus a desktop indicator; it is the agent's cursor while active. Started from the ChatGPT app icon, the Dock, or a shortcut. Draws text, drawings and annotations on a transparent full-screen overlay; overlay colours change on request; mouse speed can be slowed or sped up.

**Actions.** Click, scroll, type, move around apps and the desktop, open and switch apps. Cannot pinch/zoom; does not work while the computer is locked.

**Demonstrated tasks.** 2048 in Chrome by voice; Gmail email (recipient, body, edits) in under a second; rock-paper-scissors in Photo Booth with scores drawn over the camera; scrubbing a QuickTime video to a frame; building a Shortcut that fetches an RSS feed (stopped at a permission prompt); writing an HTML page in TextEdit and previewing it in Chrome; shopping on Target (search, add to cart); screen recordings, screenshots, web clips and Mail messages on a finger snap; custom UI drawn over Mail; a recipe shown on screen; a remote Mac run by voice; sessions of hours.

**Teaching.** Text, drawings and annotations on the overlay (for example circling where to click to teach layer masks); annotates apps while you work; on-screen text iterates faster than spoken turns.

**Voice and conversation.** Any task by talking; mix typing and speaking; **starts on partial requests** while you are still describing the task; feedback and redirection mid-task; interrupt by voice or by moving the pointer; shares ChatGPT memory.

**Speed.** Up to 17x faster than the old Computer Use (26x on the fastest, Pro 500 tier). OSWorld 2.1: similar accuracy, about 2 min per task instead of 11. Limited by app and site response speed.

**Safety and control.** Stop with the on-screen button, **Esc twice**, or the start shortcut. **Your mouse wins.** Pauses a few seconds before risky actions (sending, permanent deletion). Parallel safeguards: a risk probe plus a reasoning reviewer (cyber, bio, unintended actions). Mass deletion slowed or refused. Video, audio and images are not saved or trained on; transcripts, screen summaries and action records may be kept briefly when a check flags something.

**Limits.** Mac only (Windows "coming soon"; EU/UK/CH enterprise and Pro "coming soon"). One model only. Weekly hour caps shared with ChatGPT and Codex (about 5 h on Pro 100, 10 h on Pro 200, 25 h on Pro 500 Default, 2.7 h on Pro 500 Fastest, 5 h on Business Premium). Needs Screen Recording and Accessibility permissions. No pinch/zoom, nothing while locked, no remote control of a remote Mac from another device, no Dots integration, battery drain in long sessions. **Undocumented:** reusable routines (no sign of them), offline use (needs the cloud), background-window control.

## Part 2: Freefall (open source, MIT)

**What it is.** A voice and screen agent for macOS (Windows and Linux unsigned previews). Streams screen and voice and starts acting while you talk. A fast **decision model** answers yes/no questions so the big model only plans. Any model, no vendor SDKs.

**Companion.** A cursor-like companion flies to the target. Seven states: Idle (follows the cursor), Listening (rings follow the voice), Thinking (shimmer), Working (flies, leaves a trail), Paused (amber), Error (one shake, plain message), Done (landed and verified). A countdown pill with **Cancel** and **Now** before risky actions.

**Four modes.** **Dry-run** (shows where it would act, posts nothing). **Background** (default; acts through Accessibility while the pointer never moves). **Drive** (real mouse and keyboard; opt-in; touching the mouse stops it). **Guide** (explains, flies to the spot with a label, circles/highlights/arrows; never clicks or types).

**Command set.** Mouse move, click (left/right/middle/repeated), double click, drag, scroll, hold/release; type text, press a key or combo, hold/release a key; wait ms; inspect a region; say; done with a summary; task notes (add, activate, done, note); element commands by accessibility number (press/type/focus #N, re-checked right before acting, refused if changed); open an app, folder, URL or mail draft; guide ink (point, circle, arrow, highlight, clear), scaled for 0-1000-grid models and clipped to the frame. A handful of commands per turn, each run as soon as its line is written.

**Instant commands (no model, about 1 ms).** Scroll up/down (a bit), next/previous tab, zoom in/out, press a combo, click/double/right click at the pointer, type text, open an app/folder/site/mail draft, "again" and "a little more". All still pass the safety gate and the current mode.

**Voice and language.** Push to talk (Ctrl+Space). Partial transcripts checked while speaking. Speech-to-text from OpenAI, DeepSeek, Gemini, or local (Parakeet, Canary, Whisper; a local Whisper server bound to 127.0.0.1 that refuses other hosts, redirects and proxies). Language codes for many languages; commands stay in English. Spoken replies off by default (local or OpenAI voice); Esc or the talk shortcut stops speech.

**Models.** OpenAI Responses, OpenAI Realtime, Anthropic, Gemini, Gemini Live, Gemini Computer Use, OpenRouter, DeepSeek; local Ollama, LM Studio, vLLM, any OpenAI-compatible server; ChatGPT plan via a locked-down Codex CLI (one tool, no shell/apps/web/MCP, read-only, ephemeral). Decision models: OpenAI Decisions, any structured-output provider, TypeSafe, self-hosted Nemotron, or an offline heuristic. A scripted Demo model (no key, no network). An optional small **pointer lane** model for "click the Apply button" steps.

**Live mode (preview).** Always-on realtime session hearing you and watching about one frame a second while you talk; tools `act`, `find` (accessibility tree first, then a grounding model), `check`, `say`, `task`; Gemini Live default, OpenAI Realtime, experimental Qwen. **Private mode** captures one app and blacks out the rest. The OpenAI Realtime backend has not been run against the live API.

**Perception.** Sends only changed frames, downscaled and timestamped; Retina and multi-display aware; hide apps from capture by bundle id; the target app's accessibility elements as a numbered list; Private mode.

**Developer features.** **MCP server** (Claude Code, Codex, Cursor can watch, start tasks, send commands, ask decisions, point, stop, change mode, all through the gate; local only, bearer token for HTTP). Brain server over a local WebSocket. Six-clock latency log (observe, transport, inference, dispatch, app response, feedback) to JSONL with `replay` and `bench`. A **doctor** command (permissions, visible key names, which models answer, how to fix). **Per-app notes** (up to 10 apps, 5 notes each). A headless client; offline tests with no network or real input.

**Safety and privacy.** Asks before sending messages or email, deleting, purchases and payments, entering credentials; confirmations can be turned off. **Esc twice within 1 s** stops everything and releases held keys. Touching the mouse or keyboard stops or pauses it. Assistive pointer tolerance (gamepads, head pointers). Secure field values never read or sent. No telemetry; keys in the Keychain, given only to the brain process.

**Limits.** Mac-first (Windows/Linux unsigned previews; no Intel Macs). Heavy install (Python brain plus native client). **No memory or skills** (day 100 costs the same as day 1). **No dictation.** Live mode is a preview. Unsigned apps warn on first open.

## Part 3: Side by side

| Capability | Skydive | Freefall |
|---|---|---|
| Voice control | Yes, audio straight into the model | Yes, push to talk plus Live preview |
| Starts on a partial request | Yes | Yes |
| Click, type, scroll | Yes | Yes |
| Drag, hold, right click, double click | Not listed | Yes |
| Pinch or zoom gestures | No | Not listed (zoom by keyboard) |
| Draws text, circles, arrows on screen | Yes (overlay) | Yes (Guide mode) |
| Teaches without acting | Yes | Yes (Guide never acts) |
| Background while you use other apps | Not documented | Yes |
| Dry-run preview | Not documented | Yes |
| Pause before risky actions | Yes, a few seconds | Yes, Cancel and Now |
| Esc twice to stop | Yes | Yes |
| Choice of model | No | Any, plus local |
| Works offline | No | Yes, with local models |
| Remembers and replays a task | Not documented | No |
| Dictation into any app | Not listed | No |
| Other agents can drive it (MCP) | No | Yes |
| Platforms | macOS only | macOS, Windows/Linux previews |
| Cost | ChatGPT Pro with weekly caps | Free plus model usage |

## Part 4: What MoonLeap takes from this

Match everything above on Windows, then add what neither has:
1. **Skills that remember** (a repeated task runs offline at zero tokens) - plan phase 9.
2. **Dictation anywhere**, plus voice editing of what was dictated - phases 3 and 7.
3. **A native Windows build**, signed, with no Python - phase 11.

Must-match basics and where they land in the plan: voice and typed control (now); partial-request start (roadmap: speculative start); click, type, scroll, drag, right and double click (P6); companion with states (P2); Dry-run, Background, Drive and Guide modes (P6, P7); overlay drawing and Guide ink (P2, P7); confirm before risky actions with Cancel/Now (P1 gate, P7 countdown); Esc twice and mouse-touch pause (P6); any model plus local (P4); a decision model and offline heuristic (P7); MCP (roadmap); latency logs and per-app notes (P7); a doctor command (to add with P4).
