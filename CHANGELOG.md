# Changelog

All notable changes are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Phase 8: Skydive parity
- Screen questions ("what's on my screen", "which button clears this") with the moon pointing at the answer; "how do I…" lessons; optional vision add-on for the built-in brain.
- Always-on "Hey Moon" conversation: stays awake for follow-ups, local small talk, spoken replies, goodbyes; "Hey Mona" no longer wakes it.
- Rules by voice ("whenever I say anime time, open aniwatch.com in Brave"), startup-tab rules, opt-in double-snap trigger, Settings → Rules.
- Calendar (ICS) and email (IMAP, read-only) briefing, local by default, secrets in DPAPI, Settings → Calendar & email.
- Natural speech: self-corrections, polite wrappers, go/swipe left-right, power, absolute volume, site search, local time, talk is never a command.
- Get started page with one-click setup, a section guide and "Learn more" strips; Whisper turbo as an opt-in speech model; misheard-name repair.
- Agent: streamed line execution, user takeover stops Drive runs, shorter table, dialogs first, overlays excluded from capture, latency log and `--agent-bench`, done must match the screen.
- Safety: terminal/admin refusal for brain origins, Enter and risky-dialog confirms, look-alike and Tamil risk words, per-turn privacy routing, Wake origin, deliberate Y, screen and log secret redaction, command deny list with line tracking, fail-closed risk decider, countdown confirm, single-agent lock, signed-Ollama-only auto start, local action audit log.

### Added

- "Hey Moon": say it to start MoonLeap without the hotkey ("Hey Moon, open notepad" in one breath works). Detection runs on this PC with a 17 MB model; off until you turn it on in Settings → Speech.
- Instant screen commands, no brain needed: "new tab", "close tab", "next tab", "reopen closed tab", "go back", "refresh", "go to youtube.com", "search cats in a new tab", "scroll down", "again", "a little more", "page down", "go to the top", "zoom in", "select all", "copy", "paste", "undo", "erase it", "delete that", "save it", "save as", "find X on this page", "press control shift t" — also in Tanglish ("new tab open pannu").
- MoonLeap reads the window in front as text (buttons, fields, links; never password fields) in about 0.05–0.15 s.
- Agent mode: when nothing else understands a request, a brain reads the screen and acts step by step (asks before risky actions; Esc twice stops). Guide mode: "where is the Bluetooth setting?" points at it without clicking.
- MoonLeap starts Ollama by itself when it is the local brain and is not running. Tamil words the speech model mishears ("open pane" for "open pannu") are understood.

### Fixed

- Dictation and typing into Windows 11 Notepad no longer garble fast text.
- Built-in brain: Settings → Brains → Program "Built-in (recommended)" installs a local model in one click, like the speech models: Gemma 4 E2B (recommended, 3.1 GB), Qwen3 4B Instruct (2.5 GB) or Gemma 4 E4B (smartest, 5 GB). MoonLeap downloads its llama.cpp engine (31 MB) and the model, checks both against pinned SHA-256 hashes, starts the brain only when needed (locked to MoonLeap with a one-time key) and stops it after 10 idle minutes. No Ollama needed.
- Understands everyday, imperfect English without any brain: "can u pls open notepad", "notepad open", "i want to listen believer song", "send tarun a message i'm late", "volume increase a little", "make a whatsapp video call to amma". Sentences that only talk about apps ("i opened notepad yesterday", "chrome is open", "don't open chrome") are never acted on.
- Tanglish commands: "notepad open pannu", "chrome ah close pannu", "spotify la believer podu", "volume yethu", "tarun ku whatsapp la message anuppu naan late ah varen", "chrome la cricket score search pannu". Sentences that say not to do something are never sent to a brain.
- Brains: when MoonLeap's own rules don't understand a sentence, a language model rewrites it into a command MoonLeap knows, and the notch shows "Understood as: …". Hinglish and slang work: "bhai spotify pe believer chala do" plays Believer, "yaar notepad khol de" opens Notepad. The rewrite goes through the same rules and safety checks as your own words (closing an app asks first; it can never type, delete or force close). Use a model on your PC (Ollama, LM Studio, llama.cpp; about 1 s with Gemma) or, only if you allow it, a cloud one with your own key (Groq, OpenAI, OpenRouter, Google Gemini, Anthropic Claude, or any compatible server). Keys are encrypted for your Windows account and never stored in settings. New Settings → Brains page with Auto / Local only / Cloud only, privacy apps that never go to the cloud, and a daily cloud limit. `MoonLeap.TrayHost --ask "…"` asks a brain directly.
- Dictate anywhere: hold Right Alt, speak and let go, and the words are typed where your cursor is (or hold Ctrl+Win and say "type …"). Say "comma", "full stop", "new line"; "send it" presses Enter and "scratch that" removes what was just typed. Filler words are dropped. Snippets ("my calendly" → your link), custom words ("moon leap" → MoonLeap) and a Default or Chill style per app are on the new Settings → Dictation page. It only types into the window you were in, stops at once if the focus moves, and never types into password boxes.
- Understands many more everyday phrasings: "Go to WhatsApp and message Tarun, like, “…”", "send a WhatsApp to Tarun saying …", "tell Tarun on WhatsApp that …", "WhatsApp Tarun hi how are you"; a "?" or "!" at the end of a message is kept.
- "Play Believer on Spotify" now starts the song: MoonLeap opens Spotify's search and presses play on the matching result (only an exact or near-exact match; otherwise the search stays open for you to pick).
- Copes better with noisy rooms: stray words before or after a command are ignored ("the okay open Spotify yeah"), an echoed "open open" counts once, and common mishearings are fixed ("go to what's app and message …", "paws the music"). Talk such as "call me when you're free" is never turned into a call.
- Music by voice: "pause the music", "next song", "turn it up", "mute", and "play Believer on Spotify" (or on YouTube). "Open Spotify and play Believer" and other "open X and do Y" commands run both parts.
- The Moon companion: a small glowing crescent that floats beside the mouse pointer while MoonLeap listens, thinks and works, and hides when it is idle. Blue rings follow your voice, it turns amber when paused, shakes once on an error and shows a tick when done; a label bubble says what it is doing. It never takes the focus, clicks pass through it, it stays out of full-screen apps, and no timer runs while it rests. Settings → Companion turns it off or sets its size, "follow the pointer" or "stay in the corner", and motion. `MoonLeap.TrayHost --companion-demo` shows every state and flies it to the screen corners and the Start button.
- New MoonLeap icon (tray, apps and installer): a crescent moon and a spark on the blue tile.
- A safety check in front of risky actions: force close, ending background apps, closing as administrator and WhatsApp send/call ask first or are refused (for example "force close File Explorer"), and anything it cannot judge is refused.
- Cloud speech option (Settings → Speech → Engine → Cloud) for PCs that cannot run a local model: Groq's hosted Whisper (`whisper-large-v3-turbo` or `whisper-large-v3`) with the user's own free API key. The key is encrypted with Windows DPAPI for the current account and kept in `%LOCALAPPDATA%\MoonLeap\cloud-key.bin`, never in `settings.json`. Local stays the default; audio is sent only while Cloud is selected. Switching applies at once, and if Groq cannot be reached MoonLeap hears that utterance with an installed local model. There is no live text in cloud mode. Audio is treated before upload (rumble filtered, long silence trimmed using the Silero voice-activity model plus a loudness check, whichever hears more speech wins, level evened out, 150 ms of silence each side; `MOONLEAP_CLOUD_PREP=Raw|Padded|Light|Standard` overrides), and `MoonLeap.Eval --groq` measures the treatments on your recordings.
- Files and folders by voice: open a known place ("open downloads", "the pictures folder", "recycle bin", "this PC") or the folder in front, start Windows Terminal, PowerShell or Command Prompt there, open it in an app ("open this folder in VS Code", "open the selected file in Notepad"), create a folder or file ("create a file called notes dot txt"), and copy a path. MoonLeap reads the folder and selection from File Explorer's own window list and runs what the context menu runs; it never clicks in a window, never runs a selected program, and never deletes, renames, moves or replaces anything. "Open desktop", "open pictures", "open file explorer" and the startup folder keep their old meaning. The Commands page has a Files switch.
- Window control by voice: maximize, minimize (hide is the same, so the taskbar button always brings the window back), restore, and full screen (F11 in browsers, Win+Shift+Enter for Store apps, maximize elsewhere). "Open Chrome full screen" does it as the app opens, and "this window" means the one in front.
- Virtual desktops by voice: new desktop, go to desktop N, next and previous, move an app to a desktop, and open an app on a desktop. Uses the shell's own desktop service in-process (no admin, no injected keys) and supports Windows 11 22H2 and later; the Commands page has switches for both.
- Everyday wording for windows and desktops: "make it bigger", "send Chrome to the taskbar", "bring Chrome back", "exit full screen", "make it smaller" (restores a maximized window, otherwise minimizes), "show desktop" and "minimize everything" (Win+D, so saying it again brings the windows back), "another desktop", "second desktop", "last desktop", "other desktop", "Chrome to desktop 2", "put Notepad on desktop 2" (opens it if it is closed) and "close this desktop". "Show Chrome", "zoom Chrome", snap, and a bare "close desktop" are left alone on purpose.
- Type in an open chat: with a WhatsApp chat open in front, anything you say that is not a command is typed into the message box (never sent), and saying "send" within two minutes sends it. A short failed command like "open chrmoe" is not typed. Turn it off on the Commands page.
- Hold Ctrl+Win to talk: open, launch, close, quit and force-close (with a question first) apps by voice.
- Windows settings and tools shortcuts ("open power plan", "open device manager", ...).
- Chrome search ("search Chrome for ...").
- WhatsApp: open a chat, send a message after a spoken or typed yes, search.
- Local speech recognition with NVIDIA Parakeet models through sherpa-onnx, loaded on first use and unloaded when idle.
- The notch: a native pill at the top of the screen that shows what MoonLeap heard and did.
- A separate WPF settings app with light and dark themes.
- Install and uninstall speech models from Settings → Speech: checksum-verified download with progress and cancel, kept in `%LOCALAPPDATA%\MoonLeap\models`. With no model installed, MoonLeap says so in the notch and opens that page. A newly installed or chosen model is used without restarting.
- Learning from use: remembers confirmed aliases and prefers apps you open often when a name is misheard.
- Continuous integration (build, tests, Native AOT publish), CodeQL, and a tag-triggered release workflow.
- An installer, `MoonLeap-<version>-setup.exe`, built with Inno Setup. It installs for the current user without administrator rights, shows the interim pre-release license (`installer/EULA.txt`), adds Start menu shortcuts, and can start MoonLeap at sign-in. Uninstalling asks whether to keep your settings and speech models. The ZIP stays available as a portable download.
- Starting MoonLeap while it is already running opens Settings instead of a second copy.

### Changed

- The settings app ships self-contained, so the .NET 10 Desktop Runtime no longer has to be installed.
- The released tray host is a Windows program, so starting it opens no console window. Run from a terminal, it still prints there.
- CodeQL keeps its results as a SARIF artifact, and releases skip the build attestation, while the repository is private.

### Fixed

- Resolver: "open vsc" and "quit vsc" mean Visual Studio Code (they matched VLC); "open system environments" opens Environment Variables; a bare settings name such as "advanced display settings" is no longer read as a mumbled "close display settings"; "send a message to Julian Class hi from MoonLeap" (no "saying") now sends "hi from MoonLeap" to Julian Class instead of looking for a contact with that whole name.

- A quick "yes" or "no" is no longer lost: recording continues after the keys come up until the word has ended, and while a question waits the microphone is already open, so the reply is caught from its first sound.
- The notch no longer spins on "Understanding" when nothing was heard. It says so ("Didn't catch that", or "No sound from the microphone"), and an open question comes back on screen with a hint instead of vanishing after a short, aborted or unclear press.
- Commands spoken in quick succession are all heard and run in order. A press during the previous transcription was dropped before; a press right after a release cut into the previous recording.
- Ctrl can stay down while Win is tapped again (or the other way round) to start the next command.
- A question or a message prompt no longer times out while you are still speaking the reply.
- A missing or unplugged microphone, or a speech model that fails to load, shows an error in the notch; before, it ended the listening loop until MoonLeap was restarted.
- A bare "yes" with no question open is reported as such instead of being run as a command.
- "Open" no longer makes the next spoken command wait for the first app's window.
